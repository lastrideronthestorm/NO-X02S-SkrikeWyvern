using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace Wyvern
{
    internal sealed partial class WyvernPresentation
    {
        // Local millimetres on the 520 x 200 mm glass. Positive Y is up.
        private sealed class IntegratedReadouts
        {
            static readonly Color Lime = new Color(.48f, 1f, .49f);
            static readonly Color Cyan = new Color(.29f, .9f, .91f);
            static readonly Color White = new Color(.89f, .97f, .94f);
            static readonly Color Amber = new Color(1f, .69f, .14f);
            static readonly Color Red = new Color(1f, .27f, .17f);
            static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
            static TMP_FontAsset font;
            static Mesh rules, needle, strip;
            readonly Transform display, leftNeedle, rightNeedle, fuelBar, thrustBar;
            readonly TMP_Text speedText, altText, aglText, hdgText, leftText, rightText, fuelText, thrustText;
            readonly TMP_Text status, gearText, hookText, wingText, weaponText, countText;
            readonly Renderer port, starboard, engineL, engineR;
            readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            int lastLeft = -1, lastRight = -1;

            // A single mesh for static frames, minor divisions and dial scales.
            sealed class Drawing
            {
                readonly List<Vector3> vertices = new List<Vector3>();
                readonly List<int> triangles = new List<int>();
                internal void Line(float x, float y, float u, float v, float width = .72f)
                {
                    var a = new Vector3(x,y,0);
                    var b = new Vector3(u,v,0);
                    var n = new Vector3(y-v,u-x,0).normalized * (.5f*width);
                    int i = vertices.Count;
                    vertices.Add((a+n)*.001f); vertices.Add((b+n)*.001f);
                    vertices.Add((b-n)*.001f); vertices.Add((a-n)*.001f);
                    triangles.AddRange(new[] { i,i+1,i+2, i,i+2,i+3 });
                }
                internal void Box(float l,float b,float r,float t)
                {
                    Line(l,b,r,b); Line(r,b,r,t); Line(r,t,l,t); Line(l,t,l,b);
                }
                internal void Arc(float x,float y,float radius,float start,float sweep,int divisions)
                {
                    Vector2 Point(float a,float r) => new Vector2(x,y) +
                        new Vector2(Mathf.Cos(a*Mathf.Deg2Rad),Mathf.Sin(a*Mathf.Deg2Rad))*r;
                    var prev = Point(start,radius);
                    for (int i=0;i<=60;i++)
                    {
                        float angle = start+sweep*i/60f;
                        var p = Point(angle,radius);
                        if (i>0) Line(prev.x,prev.y,p.x,p.y,1f);
                        if (divisions>0 && (i*divisions)%60==0)
                        {
                            var q = Point(angle,radius-(i%15==0 ? 3.6f : 2f));
                            Line(p.x,p.y,q.x,q.y,1f);
                        }
                        prev=p;
                    }
                }
                internal Mesh Finish(string name)
                {
                    var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                    m.SetVertices(vertices); m.SetTriangles(triangles,0);
                    m.RecalculateNormals(); m.RecalculateBounds();
                    return m;
                }
            }

            static void BuildMeshes()
            {
                if (rules != null) return;
                var d = new Drawing();
                float[] edges = { -260,-126,41,126,260 };
                for (int i=1;i<edges.Length;i++)
                {
                    float l=edges[i-1]+1.1f, r=edges[i]-1.1f;
                    d.Box(l,-99.5f,r,99.5f);
                    d.Line(l,78,r,78);
                    d.Line(l+3,93,l+3,84,1.6f);
                }
                d.Line(-254,34,-132,34);
                d.Arc(-194,-49,40,0,360,0);
                d.Arc(-194,-49,44,30,120,6);
                d.Line(-221,-49,-204,-49,1.5f); d.Line(-204,-49,-204,-53,1.5f);
                d.Line(-184,-53,-184,-49,1.5f); d.Line(-184,-49,-167,-49,1.5f);
                for (int side=-1;side<=1;side+=2)
                {
                    d.Arc(83.5f+side*19,41,16,222,-264,12);
                    d.Line(83.5f+side*19-1,41,83.5f+side*19+1,41,2);
                }
                d.Line(47,1,120,1);
                foreach (float y in new[]{-33f,-78f})
                {
                    d.Box(49,y-5,118,y+5);
                    for(int i=0;i<=4;i++) d.Line(50+i*16.75f,y-6,50+i*16.75f,y-9);
                }
                d.Line(133,-23,253,-23); d.Line(133,-68,253,-68);
                d.Line(192,-28,192,-44);
                rules=d.Finish("Wyvern instrument divisions");
                var pointer = new Drawing();
                pointer.Line(0,0,12,0,1.8f);
                needle=pointer.Finish("Wyvern engine pointer");
                var fill = new Drawing();
                fill.Line(0,0,67,0,6);
                strip=fill.Finish("Wyvern quantity strip");
            }

            TMP_Text Text(string label,float x,float y,float w,float h,float size,
                TextAlignmentOptions align,Color color,Transform parent=null)
            {
                var node = new GameObject("MFD "+label,typeof(RectTransform)) { layer=display.gameObject.layer };
                var t=node.AddComponent<TextMeshPro>();
                t.font=font;
                t.rectTransform.SetParent(parent ?? display,false);
                t.rectTransform.localPosition=new Vector3(x+w*.5f,y,-2.3f)*.001f;
                t.rectTransform.sizeDelta=new Vector2(w,h)*.001f;
                t.alignment=align; t.color=color; t.richText=false;
                t.textWrappingMode=TextWrappingModes.NoWrap;
                t.enableAutoSizing=true; t.fontSizeMin=.045f; t.fontSizeMax=size; t.fontSize=size;
                t.overflowMode=TextOverflowModes.Ellipsis;
                t.text=label;
                return t;
            }

            void Tint(Renderer r,Color color)
            {
                block.Clear();
                block.SetColor(BaseColor,color*.18f);
                block.SetColor(EmissiveColor,color*.78f);
                r.SetPropertyBlock(block);
            }

            internal IntegratedReadouts(Transform board,Aircraft aircraft)
            {
                display=board.Find(Bindings.IntegratedMfd);
                if (font==null) font=TMP_Settings.defaultFontAsset ??
                    Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault() ??
                    TMP_FontAsset.CreateFontAsset(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
                BuildMeshes();
                var grid=display.Find("WyvernMfdRules");
                grid.GetComponent<MeshFilter>().sharedMesh=rules;
                grid.localPosition=new Vector3(0,0,-.00065f);
                Tint(grid.GetComponent<Renderer>(),new Color(.12f,.61f,.32f));
                Transform Gauge(string name,Mesh mesh,float x,float y,Color tint)
                {
                    var obj=display.Find(name);
                    obj.GetComponent<MeshFilter>().sharedMesh=mesh;
                    obj.localPosition=new Vector3(x,y,-1.6f)*.001f;
                    obj.localScale=Vector3.one;
                    Tint(obj.GetComponent<Renderer>(),tint);
                    return obj;
                }
                leftNeedle=Gauge("LeftRpmBar",needle,64.5f,41,Lime);
                rightNeedle=Gauge("RightRpmBar",needle,102.5f,41,Lime);
                fuelBar=Gauge("FuelBar",strip,50,-33,Lime);
                thrustBar=Gauge("ThrottleBar",strip,50,-78,Cyan);
                const TextAlignmentOptions L=TextAlignmentOptions.Left, R=TextAlignmentOptions.Right,
                    C=TextAlignmentOptions.Center;
                var terrain = Text("TERRAIN",-252,2,118,11,.101f,C,Red);
                terrain.ForceMeshUpdate(true);
                WyvernAudio035.BindTerrainLamp(aircraft,terrain.GetComponent<Renderer>());
                Text("FLT", -251,89,43,15,.121f,L,Cyan);
                Text("HDG", -199,89,25,15,.097f,L,Cyan);
                hdgText=Text("",-172,89,38,15,.121f,R,White);
                // The camera toggles this anchor with the scope. It covers every rule inside its bounds.
                var radar=board.Find("MfdRadarTitle") ?? display.Find("MfdRadarTitle");
                radar.SetParent(display,false);
                radar.localPosition=Vector3.zero;
                radar.localRotation=Quaternion.identity;
                Text("RADAR",-117,89,142,15,.121f,L,Cyan,radar);
                Text("ENG",50,89,68,15,.121f,L,Cyan);
                Text("SYS",135,89,40,15,.121f,L,Cyan);
                status=Text("",174,89,79,15,.103f,R,Lime);
                TMP_Text Metric(string name,float y,float size)
                {
                    Text(name,-252,y,33,16,.107f,L,Cyan);
                    return Text("",-218,y,84,17,size,R,White);
                }
                speedText=Metric("SPD",66,.153f); altText=Metric("ALT",46,.153f);
                aglText=Metric("AGL",18,.125f);
                Text("L RPM",47,67,35,12,.091f,C,Cyan);
                Text("R RPM",85,67,35,12,.091f,C,Cyan);
                leftText=Text("",47,14,35,15,.128f,C,White);
                rightText=Text("",85,14,35,15,.128f,C,White);
                Text("FUEL",49,-15,32,14,.105f,L,Cyan);
                fuelText=Text("",82,-15,36,14,.114f,R,White);
                Text("THR",49,-60,32,14,.105f,L,Cyan);
                thrustText=Text("",82,-60,36,14,.114f,R,White);
                Text("GEAR",134,-36,27,13,.092f,L,Cyan);
                gearText=Text("",162,-36,27,13,.091f,R,Lime);
                Text("HOOK",196,-36,27,13,.092f,L,Cyan);
                hookText=Text("",224,-36,29,13,.091f,R,Lime);
                Text("WING",134,-55,36,14,.099f,L,Cyan);
                wingText=Text("",172,-55,81,14,.109f,R,Lime);
                weaponText=Text("",134,-84,82,17,.119f,L,White);
                countText=Text("",218,-84,35,17,.114f,R,Lime);
                Renderer Icon(string name)
                {
                    var node=display.Find(name);
                    node.localPosition=new Vector3(.193f,.0275f,-.0013f);
                    node.localScale=Vector3.one*1.5f;
                    node.gameObject.SetActive(true);
                    return node.GetComponent<Renderer>();
                }
                var body = Icon(Bindings.MfdBody);
                // Use the fuselage authored with the moving damage layers.
                var fuselage = WyvernWingDisplay.SchematicMask(2);
                block.Clear();
                block.SetTexture("_BaseMap",fuselage);
                block.SetTexture("_EmissionMap",fuselage);
                body.SetPropertyBlock(block);
                Renderer EngineZone(int side)
                {
                    var zone = UnityEngine.Object.Instantiate(body,display,false);
                    zone.name = side == 0 ? "Engine damage L" : "Engine damage R";
                    zone.transform.localPosition += Vector3.back*.0002f;
                    var mask = WyvernWingDisplay.SchematicMask(side);
                    block.Clear();
                    block.SetTexture("_BaseMap",mask);
                    block.SetTexture("_EmissionMap",mask);
                    block.SetColor(BaseColor,Color.red);
                    block.SetColor(EmissiveColor,Color.red*1.6f);
                    zone.SetPropertyBlock(block);
                    zone.enabled=false;
                    return zone;
                }
                engineL=EngineZone(0);
                engineR=EngineZone(1);
                port=Icon(Bindings.MfdLeftSpread);
                starboard=Icon(Bindings.MfdRightSpread);
                foreach (var name in new[]{Bindings.MfdLeftFolded,Bindings.MfdRightFolded,
                    Bindings.MfdLeftTransit,Bindings.MfdRightTransit})
                    display.Find(name).gameObject.SetActive(false);
            }

            internal void Wings(WyvernWingState state,bool failedL,bool failedR)
            {
                engineL.enabled=failedL;
                engineR.enabled=failedR;
                Side(port,true,state.LeftDisplay,state.LeftJammed,state.LeftDetached,ref lastLeft);
                Side(starboard,false,state.RightDisplay,state.RightJammed,state.RightDetached,ref lastRight);
            }

            void Side(Renderer r,bool left,float spread,bool jam,bool lost,ref int last)
            {
                int key=WyvernWingDisplay.Frame(spread)+(jam?64:0)+(lost?128:0);
                if (last==key) return;
                var color=lost?Red:jam?Amber:Lime;
                block.Clear();
                WyvernWingDisplay.Bind(block,left,spread,lost);
                block.SetColor(BaseColor,lost || jam ? color : new Color(.16f,.75f,.30f,1f));
                block.SetColor(EmissiveColor,lost || jam ? color*.75f : new Color(.12f,.52f,.20f,1f));
                r.SetPropertyBlock(block);
                last=key;
            }

            static string Percent(float ratio) => float.IsNaN(ratio) || float.IsInfinity(ratio)
                ? "-" : Mathf.RoundToInt(ratio*100f)+"%";

            internal void Update(float speed,float altitude,float agl,int heading,float left,float right,
                float fuel,float throttle,string gear,string wing,string hook,string caution,
                string weapon,string quantity,WyvernWingState state)
            {
                speedText.text=$"{speed:F0} km/h"; altText.text=$"{altitude:F0} m";
                aglText.text=$"{agl:F0} m"; hdgText.text=$"{heading:000}°";
                leftText.text=Percent(left); rightText.text=Percent(right);
                leftNeedle.localRotation=Quaternion.Euler(0,0,222-264*Mathf.Clamp01(left));
                rightNeedle.localRotation=Quaternion.Euler(0,0,222-264*Mathf.Clamp01(right));
                fuelText.text=Percent(fuel); thrustText.text=Percent(throttle);
                fuelBar.localScale=new Vector3(Mathf.Clamp01(fuel),1,1);
                thrustBar.localScale=new Vector3(Mathf.Clamp01(throttle),1,1);
                gearText.text=gear; hookText.text=hook;
                gearText.color=gear=="TRANSIT"?Amber:Lime;
                wingText.text=state.LeftDetached?(state.RightDetached?"BOTH LOST":"L LOST"):state.RightDetached?"R LOST":wing;
                wingText.color=state.LeftDetached||state.RightDetached?Red:state.LeftJammed||state.RightJammed?Amber:Lime;
                status.text=caution=="NOMINAL"?"OK":caution;
                status.color=caution=="NOMINAL"?Lime:caution.Contains("FAIL")||caution=="DUAL ENG"?Red:Amber;
                weaponText.text=ShortDisplayName(weapon);
                countText.text=quantity=="—"?"":"×"+quantity;
            }
        }
    }
}