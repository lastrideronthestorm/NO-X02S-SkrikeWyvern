param(
    [string]$SourceRoot = 'D:\Downloads\aircraft_damage_layers',
    [string]$OutputAssetsRoot = (Join-Path $PSScriptRoot 'Assets'),
    [string]$AuditOutDir = ''
)

$ErrorActionPreference = 'Stop'

$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class WyvernUiPrep {
    private sealed class Img {
        public readonly int W;
        public readonly int H;
        public readonly byte[] Alpha; // 0..255 white-line intensity

        public Img(int w, int h) {
            W = w;
            H = h;
            Alpha = new byte[w * h];
        }

        public static Img LoadWhiteMask(string path, int noiseThreshold, float gain) {
            using (var bmp = (Bitmap)Image.FromFile(path)) {
                int w = bmp.Width, h = bmp.Height;
                var img = new Img(w, h);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[data.Stride * h];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                bmp.UnlockBits(data);
                for (int y = 0; y < h; y++) {
                    int row = y * data.Stride;
                    for (int x = 0; x < w; x++) {
                        int i = row + x * 4;
                        byte b = bytes[i];
                        byte g = bytes[i + 1];
                        byte r = bytes[i + 2];
                        byte a = bytes[i + 3];
                        int lum = Math.Max(r, Math.Max(g, b));
                        int eff = Math.Min(a, lum);
                        if (eff <= noiseThreshold) continue;
                        int boosted = (int)Math.Round(eff * gain);
                        img.Alpha[y * w + x] = (byte)Math.Min(255, Math.Max(0, boosted));
                    }
                }
                return img;
            }
        }

        public byte SampleBilinear(double sx, double sy) {
            int x0 = (int)Math.Floor(sx);
            int y0 = (int)Math.Floor(sy);
            if (x0 < -1 || y0 < -1 || x0 >= W || y0 >= H) return 0;
            double fx = sx - x0, fy = sy - y0;
            double sum = 0;
            for (int oy = 0; oy <= 1; oy++) {
                int yy = y0 + oy;
                if (yy < 0 || yy >= H) continue;
                double wy = oy == 0 ? (1.0 - fy) : fy;
                for (int ox = 0; ox <= 1; ox++) {
                    int xx = x0 + ox;
                    if (xx < 0 || xx >= W) continue;
                    double wx = ox == 0 ? (1.0 - fx) : fx;
                    sum += Alpha[yy * W + xx] * wx * wy;
                }
            }
            int v = (int)Math.Round(sum);
            return (byte)Math.Min(255, Math.Max(0, v));
        }

        public Img ResampleAffine(int outW, int outH, double scale, double dx, double dy) {
            var res = new Img(outW, outH);
            double cxOut = outW * 0.5, cyOut = outH * 0.5;
            double cxIn = W * 0.5, cyIn = H * 0.5;
            for (int y = 0; y < outH; y++) {
                double sy = (y - dy - cyOut) / scale + cyIn;
                for (int x = 0; x < outW; x++) {
                    double sx = (x - dx - cxOut) / scale + cxIn;
                    res.Alpha[y * outW + x] = SampleBilinear(sx, sy);
                }
            }
            return res;
        }

        public Img RotateAround(double pivotX, double pivotY, double angleDeg) {
            var res = new Img(W, H);
            double rad = angleDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            for (int y = 0; y < H; y++) {
                double py = y - pivotY;
                for (int x = 0; x < W; x++) {
                    double px = x - pivotX;
                    // inverse rotation: src = R(-theta) * p + pivot
                    double sx = px * cos + py * sin + pivotX;
                    double sy = -px * sin + py * cos + pivotY;
                    res.Alpha[y * W + x] = SampleBilinear(sx, sy);
                }
            }
            return res;
        }

        public Img CropPredicate(Func<int, int, bool> keep) {
            var res = new Img(W, H);
            for (int y = 0; y < H; y++) {
                for (int x = 0; x < W; x++) {
                    byte v = Alpha[y * W + x];
                    if (v > 0 && keep(x, y)) res.Alpha[y * W + x] = v;
                }
            }
            return res;
        }

        public Img DilatePlus(int radius, float factor) {
            var res = new Img(W, H);
            for (int y = 0; y < H; y++) {
                for (int x = 0; x < W; x++) {
                    int center = Alpha[y * W + x];
                    int best = center;
                    for (int oy = -radius; oy <= radius; oy++) {
                        int yy = y + oy;
                        if (yy < 0 || yy >= H) continue;
                        for (int ox = -radius; ox <= radius; ox++) {
                            if (Math.Abs(ox) + Math.Abs(oy) > radius) continue;
                            int xx = x + ox;
                            if (xx < 0 || xx >= W) continue;
                            int n = (int)Math.Round(Alpha[yy * W + xx] * factor);
                            if (n > best) best = n;
                        }
                    }
                    res.Alpha[y * W + x] = (byte)Math.Min(255, best);
                }
            }
            return res;
        }

        public Img DownsampleTo(int targetW, int targetH, float gain) {
            var res = new Img(targetW, targetH);
            int stepX = W / targetW;
            int stepY = H / targetH;
            for (int y = 0; y < targetH; y++) {
                for (int x = 0; x < targetW; x++) {
                    int maxVal = 0;
                    int sumVal = 0;
                    for (int sy = 0; sy < stepY; sy++) {
                        int yy = y * stepY + sy;
                        for (int sx = 0; sx < stepX; sx++) {
                            int v = Alpha[yy * W + (x * stepX + sx)];
                            if (v > maxVal) maxVal = v;
                            sumVal += v;
                        }
                    }
                    float avg = sumVal / (float)(stepX * stepY);
                    int blended = (int)Math.Round((maxVal * 0.72f + avg * 0.28f) * gain);
                    res.Alpha[y * targetW + x] = (byte)Math.Min(255, Math.Max(0, blended));
                }
            }
            return res;
        }

        public static Img Union(params Img[] layers) {
            int w = layers[0].W, h = layers[0].H;
            var res = new Img(w, h);
            foreach (var layer in layers) {
                for (int i = 0; i < w * h; i++) {
                    if (layer.Alpha[i] > res.Alpha[i]) res.Alpha[i] = layer.Alpha[i];
                }
            }
            return res;
        }

        public void SaveWhitePng(string path) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb)) {
                var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[data.Stride * H];
                for (int y = 0; y < H; y++) {
                    int row = y * data.Stride;
                    for (int x = 0; x < W; x++) {
                        byte a = Alpha[y * W + x];
                        if (a == 0) continue;
                        int i = row + x * 4;
                        bytes[i] = 255;
                        bytes[i + 1] = 255;
                        bytes[i + 2] = 255;
                        bytes[i + 3] = a;
                    }
                }
                Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
                bmp.UnlockBits(data);
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }

    private static bool IsMfdBodyPixel(int x, int y) {
        int dx = Math.Abs(x - 1022);
        if (y < 680) return dx <= 145;
        if (y < 1050) return dx <= 138;
        return dx <= 152;
    }

    private static void SaveAuditGrid(string path, int cols, int rows, int cellSize, params KeyValuePair<string, Img>[] panels) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        int w = cols * cellSize, h = rows * cellSize;
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
            using (var g = Graphics.FromImage(bmp)) {
                g.Clear(Color.FromArgb(255, 16, 22, 24));
                var font = new Font("Consolas", 12, FontStyle.Bold);
                for (int idx = 0; idx < panels.Length; idx++) {
                    int col = idx % cols, row = idx / cols;
                    int ox = col * cellSize, oy = row * cellSize;
                    g.DrawRectangle(Pens.DimGray, ox, oy, cellSize - 1, cellSize - 1);
                    var img = panels[idx].Value;
                    using (var sub = new Bitmap(img.W, img.H, PixelFormat.Format32bppArgb)) {
                        var d = sub.LockBits(new Rectangle(0, 0, img.W, img.H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        var px = new byte[d.Stride * img.H];
                        for (int y = 0; y < img.H; y++) {
                            int r = y * d.Stride;
                            for (int x = 0; x < img.W; x++) {
                                byte a = img.Alpha[y * img.W + x];
                                if (a == 0) continue;
                                int p = r + x * 4;
                                px[p] = 150; px[p + 1] = 255; px[p + 2] = 160; px[p + 3] = a;
                            }
                        }
                        Marshal.Copy(px, 0, d.Scan0, px.Length);
                        sub.UnlockBits(d);
                        g.DrawImage(sub, ox, oy, cellSize, cellSize);
                    }
                    g.DrawString(panels[idx].Key, font, Brushes.White, ox + 8, oy + 8);
                }
                font.Dispose();
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }

    public static void Run(string sourceRoot, string assetsRoot, string auditDir) {
        string cockpitOut = Path.Combine(assetsRoot, "Cockpit");
        string damageOut = Path.Combine(assetsRoot, "DamageUi");

        // 1. COCKPIT MFD ICONS from StrikeWyvernOpen / StrikeWyvernClosed (2048x2048 -> 512x512)
        var openFull = Img.LoadWhiteMask(Path.Combine(sourceRoot, "StrikeWyvernOpen.png"), 24, 1.15f);
        var closedRaw = Img.LoadWhiteMask(Path.Combine(sourceRoot, "StrikeWyvernClosed.png"), 24, 1.15f);
        var closedAligned = closedRaw.ResampleAffine(2048, 2048, 0.960, 0.0, 62.0);

        var mfdBody2048 = openFull.CropPredicate((x, y) => IsMfdBodyPixel(x, y));
        var mfdLeftSpread2048 = openFull.CropPredicate((x, y) => x < 1022 && !IsMfdBodyPixel(x, y));
        var mfdRightSpread2048 = openFull.CropPredicate((x, y) => x >= 1022 && !IsMfdBodyPixel(x, y));
        var mfdLeftFolded2048 = closedAligned.CropPredicate((x, y) => x < 1022 && !IsMfdBodyPixel(x, y));
        var mfdRightFolded2048 = closedAligned.CropPredicate((x, y) => x >= 1022 && !IsMfdBodyPixel(x, y));

        // Build unmistakable mid-transit wings along the real diagonal fold hinge (2048px: (496,1218)->(578,1524) on Left)
        Func<Img, bool, Img> makeMfdTransit = (spreadSide, isLeft) => {
            Func<int, double> hingeX = y => 496.0 + (y - 1218.0) * (578.0 - 496.0) / (1524.0 - 1218.0);
            Func<int, int, bool> isOuter = (x, y) => {
                if (y < 1100 || y >= 1560) return false;
                double hx = hingeX(y);
                return isLeft ? (x < hx) : (x > 2044.0 - hx);
            };
            var stationary = spreadSide.CropPredicate((x, y) => !isOuter(x, y));
            var movingWing = spreadSide.CropPredicate((x, y) => isOuter(x, y));
            double px = isLeft ? 520.0 : (2044.0 - 520.0);
            double py = 1310.0;
            var rotated = movingWing.RotateAround(px, py, isLeft ? -52.0 : 52.0)
                .CropPredicate((x, y) => isLeft ? (x < hingeX(y) + 8.0) : (x > 2044.0 - hingeX(y) - 8.0));
            // Subtle chevron ticks on rotated wing so mid-travel/jam is visually unmistakable
            var dashed = rotated.CropPredicate((x, y) => ((x + y) / 14) % 4 != 0);
            return Img.Union(stationary, dashed);
        };
        var mfdLeftTransit2048 = makeMfdTransit(mfdLeftSpread2048, true);
        var mfdRightTransit2048 = makeMfdTransit(mfdRightSpread2048, false);

        Func<Img, Img> finishMfd = src2048 => src2048.DilatePlus(2, 0.78f).DownsampleTo(512, 512, 1.15f);
        var mfdBody = finishMfd(mfdBody2048);
        var mfdLeftSpread = finishMfd(mfdLeftSpread2048);
        var mfdRightSpread = finishMfd(mfdRightSpread2048);
        var mfdLeftFolded = finishMfd(mfdLeftFolded2048);
        var mfdRightFolded = finishMfd(mfdRightFolded2048);
        var mfdLeftTransit = finishMfd(mfdLeftTransit2048);
        var mfdRightTransit = finishMfd(mfdRightTransit2048);

        mfdBody.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_body.png"));
        mfdLeftSpread.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_left_spread.png"));
        mfdRightSpread.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_right_spread.png"));
        mfdLeftFolded.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_left_folded.png"));
        mfdRightFolded.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_right_folded.png"));
        mfdLeftTransit.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_left_transit.png"));
        mfdRightTransit.SaveWhitePng(Path.Combine(cockpitOut, "x02s_mfd_right_transit.png"));

        // Update legacy combined full icons too
        Img.Union(mfdBody, mfdLeftSpread, mfdRightSpread).SaveWhitePng(Path.Combine(assetsRoot, "x02s_cockpit_outline.png"));
        Img.Union(mfdBody, mfdLeftFolded, mfdRightFolded).SaveWhitePng(Path.Combine(assetsRoot, "x02s_cockpit_folded.png"));

        // 2. DAMAGE UI LAYERS (1024x1024 -> 512x512)
        string spreadDir = Path.Combine(sourceRoot, @"aircraft_1_forward_swept\layers");
        string foldedDir = Path.Combine(sourceRoot, @"aircraft_2_swept_back\layers");
        Func<string, Img> loadSpread = file => Img.LoadWhiteMask(Path.Combine(spreadDir, file), 20, 1.15f);
        Func<string, Img> loadFolded = file => Img.LoadWhiteMask(Path.Combine(foldedDir, file), 20, 1.15f).ResampleAffine(1024, 1024, 1.015, 0.0, 36.0);

        var spFuselage = loadSpread("fuselage.png");
        var spCockpit = loadSpread("cockpit.png");
        var spEngL = loadSpread("engine_left.png");
        var spEngR = loadSpread("engine_right.png");
        var spRootL = loadSpread("wing_root_left.png");
        var spRootR = loadSpread("wing_root_right.png");
        var spCanL = loadSpread("canard_left.png");
        var spCanR = loadSpread("canard_right.png");
        var spInL = loadSpread("wing_inner_left.png");
        var spInR = loadSpread("wing_inner_right.png");
        var spOutL = loadSpread("wing_outer_left.png");
        var spOutR = loadSpread("wing_outer_right.png");
        var spTipL = loadSpread("wingtip_left.png");
        var spTipR = loadSpread("wingtip_right.png");
        var spTailL = loadSpread("tail_left.png");
        var spTailR = loadSpread("tail_right.png");
        var spGearF = loadSpread("landing_gear_nose.png");
        var spGearL = loadSpread("landing_gear_left.png");
        var spGearR = loadSpread("landing_gear_right.png");

        var fdCanL = loadFolded("canard_left.png");
        var fdCanR = loadFolded("canard_right.png");
        var fdInL = loadFolded("wing_inner_left.png");
        var fdInR = loadFolded("wing_inner_right.png");
        var fdOutL = loadFolded("wing_outer_left.png");
        var fdOutR = loadFolded("wing_outer_right.png");
        var fdTipL = loadFolded("wingtip_left.png");
        var fdTipR = loadFolded("wingtip_right.png");
        var fdTailL = loadFolded("tail_left.png");
        var fdTailR = loadFolded("tail_right.png");

        // Split multi-part source layers strictly along anatomical/hitbox boundaries with zero overlap
        var dmgNose = spFuselage.CropPredicate((x, y) => y < 128);
        var dmgFuselageF = spFuselage.CropPredicate((x, y) => y >= 128 && y < 480);
        var dmgCenter = spFuselage.CropPredicate((x, y) => y >= 480 && y < 700 && Math.Abs(x - 512) <= 74);
        var dmgFuselageR = spFuselage.CropPredicate((x, y) => y >= 700 && y < 915 && Math.Abs(x - 512) <= 74);
        var dmgTail = spFuselage.CropPredicate((x, y) => y >= 915 && Math.Abs(x - 512) <= 32);
        var dmgCockpit = spCockpit;

        var dmgEngL = spEngL.CropPredicate((x, y) => y < 888);
        var dmgNozzleL = spEngL.CropPredicate((x, y) => y >= 888);
        var dmgEngR = spEngR.CropPredicate((x, y) => y < 888);
        var dmgNozzleR = spEngR.CropPredicate((x, y) => y >= 888);

        var dmgGearbayL = Img.Union(spRootL, spFuselage.CropPredicate((x, y) => y >= 480 && y < 700 && x < 438));
        var dmgGearbayR = Img.Union(spRootR, spFuselage.CropPredicate((x, y) => y >= 480 && y < 700 && x > 586));

        var dmgTailL = Img.Union(spTailL.CropPredicate((x, y) => x >= 406), spFuselage.CropPredicate((x, y) => (y >= 700 && y < 915 && x < 438) || (y >= 915 && x < 480)));
        var dmgTailR = Img.Union(spTailR.CropPredicate((x, y) => x <= 618), spFuselage.CropPredicate((x, y) => (y >= 700 && y < 915 && x > 586) || (y >= 915 && x > 544)));

        var dmgWingRootLSpread = spCanL;
        var dmgWingRootRSpread = spCanR;
        var dmgWingRootLFolded = fdCanL.CropPredicate((x, y) => x < 437);
        var dmgWingRootRFolded = fdCanR.CropPredicate((x, y) => x > 587);

        var dmgWing1LSpread = spInL;
        var dmgWing1RSpread = spInR;
        var dmgWing1LFolded = fdInL.CropPredicate((x, y) => x < 395);
        var dmgWing1RFolded = fdInR.CropPredicate((x, y) => x > 629);

        var dmgWing2LSpread = spOutL.CropPredicate((x, y) => x >= 212);
        var dmgWingtipLSpread = Img.Union(spTipL, spOutL.CropPredicate((x, y) => x < 212));
        var dmgWing2RSpread = spOutR.CropPredicate((x, y) => x <= 812);
        var dmgWingtipRSpread = Img.Union(spTipR, spOutR.CropPredicate((x, y) => x > 812));

        var dmgWing2LFolded = fdOutL.CropPredicate((x, y) => x >= 290);
        var dmgWingtipLFolded = Img.Union(fdTipL, fdOutL.CropPredicate((x, y) => x < 290));
        var dmgWing2RFolded = fdOutR.CropPredicate((x, y) => x <= 734);
        var dmgWingtipRFolded = Img.Union(fdTipR, fdOutR.CropPredicate((x, y) => x > 734));

        var dmgElevLSpread = spTailL.CropPredicate((x, y) => x < 406);
        var dmgElevRSpread = spTailR.CropPredicate((x, y) => x > 618);
        var dmgElevLFolded = fdTailL.CropPredicate((x, y) => x < 406);
        var dmgElevRFolded = fdTailR.CropPredicate((x, y) => x > 618);

        // Mid-transit parts on Damage UI: rotate spread wing2 & wingtip around hinge leading-mid (260, 655) / (764, 655) by -52 / +52 deg
        Func<int, double> dmgHingeX = y => 248.0 + (y - 609.0) * (289.0 - 248.0) / (762.0 - 609.0);
        var dmgWing2LTransit = dmgWing2LSpread.RotateAround(260.0, 655.0, -52.0).CropPredicate((x, y) => x < dmgHingeX(y) + 4.0);
        var dmgWingtipLTransit = dmgWingtipLSpread.RotateAround(260.0, 655.0, -52.0).CropPredicate((x, y) => x < dmgHingeX(y) + 4.0);
        var dmgWing2RTransit = dmgWing2RSpread.RotateAround(764.0, 655.0, 52.0).CropPredicate((x, y) => x > 1024.0 - dmgHingeX(y) - 4.0);
        var dmgWingtipRTransit = dmgWingtipRSpread.RotateAround(764.0, 655.0, 52.0).CropPredicate((x, y) => x > 1024.0 - dmgHingeX(y) - 4.0);

        // Dynamic Left / Right silhouette backgrounds so healthy background exactly matches Spread / Folded / Transit / Asymmetrical states
        var dmgBgBody = Img.Union(dmgNose, dmgCockpit, dmgFuselageF, dmgCenter, dmgFuselageR, dmgTail, dmgEngL, dmgEngR, dmgNozzleL, dmgNozzleR, dmgGearbayL, dmgGearbayR, dmgTailL, dmgTailR);
        var dmgBgLSpread = Img.Union(dmgWingRootLSpread, dmgWing1LSpread, dmgWing2LSpread, dmgWingtipLSpread, dmgElevLSpread);
        var dmgBgLFolded = Img.Union(dmgWingRootLFolded, dmgWing1LFolded, dmgWing2LFolded, dmgWingtipLFolded, dmgElevLFolded);
        var dmgBgLTransit = Img.Union(dmgWingRootLSpread, dmgWing1LSpread, dmgWing2LTransit, dmgWingtipLTransit, dmgElevLSpread);
        var dmgBgRSpread = Img.Union(dmgWingRootRSpread, dmgWing1RSpread, dmgWing2RSpread, dmgWingtipRSpread, dmgElevRSpread);
        var dmgBgRFolded = Img.Union(dmgWingRootRFolded, dmgWing1RFolded, dmgWing2RFolded, dmgWingtipRFolded, dmgElevRFolded);
        var dmgBgRTransit = Img.Union(dmgWingRootRSpread, dmgWing1RSpread, dmgWing2RTransit, dmgWingtipRTransit, dmgElevRSpread);

        Func<Img, Img> finishDmg = src1024 => src1024.DilatePlus(1, 0.80f).DownsampleTo(512, 512, 1.15f);

        var outputs = new Dictionary<string, Img> {
            { "dmg_bg_body", finishDmg(dmgBgBody) },
            { "dmg_bg_L_spread", finishDmg(dmgBgLSpread) },
            { "dmg_bg_L_folded", finishDmg(dmgBgLFolded) },
            { "dmg_bg_L_transit", finishDmg(dmgBgLTransit) },
            { "dmg_bg_R_spread", finishDmg(dmgBgRSpread) },
            { "dmg_bg_R_folded", finishDmg(dmgBgRFolded) },
            { "dmg_bg_R_transit", finishDmg(dmgBgRTransit) },
            { "dmg_nose", finishDmg(dmgNose) },
            { "dmg_cockpit", finishDmg(dmgCockpit) },
            { "dmg_fuselage_F", finishDmg(dmgFuselageF) },
            { "dmg_Multirole1", finishDmg(dmgCenter) },
            { "dmg_fuselage_R", finishDmg(dmgFuselageR) },
            { "dmg_tail", finishDmg(dmgTail) },
            { "dmg_engine_L", finishDmg(dmgEngL) },
            { "dmg_engine_R", finishDmg(dmgEngR) },
            { "dmg_nozzle_L", finishDmg(dmgNozzleL) },
            { "dmg_nozzle_R", finishDmg(dmgNozzleR) },
            { "dmg_gearbay_L", finishDmg(dmgGearbayL) },
            { "dmg_gearbay_R", finishDmg(dmgGearbayR) },
            { "dmg_tail_L", finishDmg(dmgTailL) },
            { "dmg_tail_R", finishDmg(dmgTailR) },
            { "dmg_gear_F", finishDmg(spGearF) },
            { "dmg_gear_L", finishDmg(spGearL) },
            { "dmg_gear_R", finishDmg(spGearR) },
            { "dmg_wingRoot_L_spread", finishDmg(dmgWingRootLSpread) },
            { "dmg_wingRoot_L_folded", finishDmg(dmgWingRootLFolded) },
            { "dmg_wingRoot_R_spread", finishDmg(dmgWingRootRSpread) },
            { "dmg_wingRoot_R_folded", finishDmg(dmgWingRootRFolded) },
            { "dmg_wing1_L_spread", finishDmg(dmgWing1LSpread) },
            { "dmg_wing1_L_folded", finishDmg(dmgWing1LFolded) },
            { "dmg_wing1_R_spread", finishDmg(dmgWing1RSpread) },
            { "dmg_wing1_R_folded", finishDmg(dmgWing1RFolded) },
            { "dmg_wing2_L_spread", finishDmg(dmgWing2LSpread) },
            { "dmg_wing2_L_folded", finishDmg(dmgWing2LFolded) },
            { "dmg_wing2_L_transit", finishDmg(dmgWing2LTransit) },
            { "dmg_wing2_R_spread", finishDmg(dmgWing2RSpread) },
            { "dmg_wing2_R_folded", finishDmg(dmgWing2RFolded) },
            { "dmg_wing2_R_transit", finishDmg(dmgWing2RTransit) },
            { "dmg_wingtip_L_spread", finishDmg(dmgWingtipLSpread) },
            { "dmg_wingtip_L_folded", finishDmg(dmgWingtipLFolded) },
            { "dmg_wingtip_L_transit", finishDmg(dmgWingtipLTransit) },
            { "dmg_wingtip_R_spread", finishDmg(dmgWingtipRSpread) },
            { "dmg_wingtip_R_folded", finishDmg(dmgWingtipRFolded) },
            { "dmg_wingtip_R_transit", finishDmg(dmgWingtipRTransit) },
            { "dmg_elevator_L_spread", finishDmg(dmgElevLSpread) },
            { "dmg_elevator_L_folded", finishDmg(dmgElevLFolded) },
            { "dmg_elevator_R_spread", finishDmg(dmgElevRSpread) },
            { "dmg_elevator_R_folded", finishDmg(dmgElevRFolded) },
        };

        foreach (var kv in outputs) kv.Value.SaveWhitePng(Path.Combine(damageOut, kv.Key + ".png"));
        Console.WriteLine("[Prepare-WyvernUiAssets] Wrote 7 MFD layers (+2 legacy) and " + outputs.Count + " Damage UI sprites.");

        if (!string.IsNullOrEmpty(auditDir)) {
            SaveAuditGrid(Path.Combine(auditDir, "mfd_audit.png"), 4, 1, 512,
                new KeyValuePair<string, Img>("Spread (Body+L+R)", Img.Union(mfdBody, mfdLeftSpread, mfdRightSpread)),
                new KeyValuePair<string, Img>("Asym (L Spread / R Jam Transit)", Img.Union(mfdBody, mfdLeftSpread, mfdRightTransit)),
                new KeyValuePair<string, Img>("Asym (L Jam Spread / R Folded)", Img.Union(mfdBody, mfdLeftSpread, mfdRightFolded)),
                new KeyValuePair<string, Img>("Folded (Body+L+R)", Img.Union(mfdBody, mfdLeftFolded, mfdRightFolded)));

            SaveAuditGrid(Path.Combine(auditDir, "dmg_audit.png"), 4, 1, 512,
                new KeyValuePair<string, Img>("Damage Spread", Img.Union(outputs["dmg_bg_body"], outputs["dmg_bg_L_spread"], outputs["dmg_bg_R_spread"])),
                new KeyValuePair<string, Img>("Damage L Spread / R Transit", Img.Union(outputs["dmg_bg_body"], outputs["dmg_bg_L_spread"], outputs["dmg_bg_R_transit"])),
                new KeyValuePair<string, Img>("Damage L Fold / R Spread", Img.Union(outputs["dmg_bg_body"], outputs["dmg_bg_L_folded"], outputs["dmg_bg_R_spread"])),
                new KeyValuePair<string, Img>("Damage Folded", Img.Union(outputs["dmg_bg_body"], outputs["dmg_bg_L_folded"], outputs["dmg_bg_R_folded"])));

            var coloredParts = new Dictionary<string, Color> {
                { "dmg_nose", Color.White },
                { "dmg_cockpit", Color.Cyan },
                { "dmg_fuselage_F", Color.LightGray },
                { "dmg_Multirole1", Color.CornflowerBlue },
                { "dmg_fuselage_R", Color.Silver },
                { "dmg_tail", Color.Violet },
                { "dmg_gearbay_L", Color.MediumPurple },
                { "dmg_gearbay_R", Color.Orchid },
                { "dmg_engine_L", Color.Orange },
                { "dmg_engine_R", Color.DarkOrange },
                { "dmg_nozzle_L", Color.Red },
                { "dmg_nozzle_R", Color.Crimson },
                { "dmg_tail_L", Color.Gold },
                { "dmg_tail_R", Color.Yellow },
                { "dmg_elevator_L_spread", Color.Khaki },
                { "dmg_elevator_R_spread", Color.PaleGoldenrod },
                { "dmg_wingRoot_L_spread", Color.SandyBrown },
                { "dmg_wingRoot_R_spread", Color.BurlyWood },
                { "dmg_wing1_L_spread", Color.LimeGreen },
                { "dmg_wing1_R_spread", Color.MediumSeaGreen },
                { "dmg_wing2_L_spread", Color.DodgerBlue },
                { "dmg_wing2_R_spread", Color.DeepSkyBlue },
                { "dmg_wingtip_L_spread", Color.HotPink },
                { "dmg_wingtip_R_spread", Color.DeepPink },
                { "dmg_gear_F", Color.White },
                { "dmg_gear_L", Color.White },
                { "dmg_gear_R", Color.White },
            };
            using (var cbmp = new Bitmap(512, 512, PixelFormat.Format32bppArgb)) {
                var d = cbmp.LockBits(new Rectangle(0, 0, 512, 512), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var px = new byte[d.Stride * 512];
                for (int i = 0; i < px.Length; i += 4) { px[i] = 22; px[i + 1] = 18; px[i + 2] = 16; px[i + 3] = 255; }
                foreach (var kv in coloredParts) {
                    var img = outputs[kv.Key];
                    var c = kv.Value;
                    for (int y = 0; y < 512; y++) {
                        int r = y * d.Stride;
                        for (int x = 0; x < 512; x++) {
                            byte a = img.Alpha[y * 512 + x];
                            if (a < 20) continue;
                            float af = a / 255f;
                            int p = r + x * 4;
                            px[p] = (byte)Math.Min(255, px[p] * (1 - af) + c.B * af);
                            px[p + 1] = (byte)Math.Min(255, px[p + 1] * (1 - af) + c.G * af);
                            px[p + 2] = (byte)Math.Min(255, px[p + 2] * (1 - af) + c.R * af);
                        }
                    }
                }
                Marshal.Copy(px, 0, d.Scan0, px.Length);
                cbmp.UnlockBits(d);
                cbmp.Save(Path.Combine(auditDir, "dmg_parts_audit.png"), ImageFormat.Png);
            }
        }
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing
[WyvernUiPrep]::Run($SourceRoot, $OutputAssetsRoot, $AuditOutDir)
