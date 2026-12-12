using System;

namespace SimHub.MsiMysticLight
{
    public readonly struct MappedColor
    {
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }
        public bool IsFlashingOff { get; }

        public MappedColor(byte r, byte g, byte b, bool isFlashingOff = false)
        {
            R = r;
            G = g;
            B = b;
            IsFlashingOff = isFlashingOff;
        }
    }

    public static class RpmColorMapper
    {
        public static MappedColor Compute(double rpmPercent, bool redLineReached, long nowMs, MsiMysticLightSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            double clampedPercent = Clamp(rpmPercent, 0.0, 100.0);
            double start = Clamp(settings.StartPercent, 0.0, 97.0);
            double mid = Clamp(Math.Max(start + 1.0, settings.MidPercent), start + 1.0, 98.0);
            double redline = Clamp(Math.Max(mid + 1.0, settings.RedlinePercent), mid + 1.0, 100.0);

            if (redLineReached || clampedPercent >= redline)
            {
                if (settings.RedlineFlashEnabled)
                {
                    long interval = Math.Max(30, settings.FlashIntervalMs);
                    bool flashOn = ((nowMs / interval) % 2) == 0;
                    if (!flashOn)
                    {
                        return new MappedColor(0, 0, 0, isFlashingOff: true);
                    }

                    return ScaleByBrightness(settings.FlashR, settings.FlashG, settings.FlashB, settings.BrightnessPercent, isFlashingOff: false);
                }

                return ScaleByBrightness(settings.HighR, settings.HighG, settings.HighB, settings.BrightnessPercent, isFlashingOff: false);
            }

            double r, g, b;
            if (clampedPercent <= start)
            {
                r = settings.LowR;
                g = settings.LowG;
                b = settings.LowB;
            }
            else if (clampedPercent <= mid)
            {
                double t = (clampedPercent - start) / (mid - start);
                r = Lerp(settings.LowR, settings.MidR, t);
                g = Lerp(settings.LowG, settings.MidG, t);
                b = Lerp(settings.LowB, settings.MidB, t);
            }
            else
            {
                double t = (clampedPercent - mid) / (redline - mid);
                r = Lerp(settings.MidR, settings.HighR, t);
                g = Lerp(settings.MidG, settings.HighG, t);
                b = Lerp(settings.MidB, settings.HighB, t);
            }

            return ScaleByBrightness(r, g, b, settings.BrightnessPercent, isFlashingOff: false);
        }

        public static MappedColor ScaleByBrightness(double r, double g, double b, double brightnessPercent, bool isFlashingOff = false)
        {
            double factor = Clamp(brightnessPercent, 0.0, 100.0) / 100.0;
            return new MappedColor(
                ClampByte(r * factor),
                ClampByte(g * factor),
                ClampByte(b * factor),
                isFlashingOff);
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static byte ClampByte(double value)
        {
            int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            if (rounded < 0) return 0;
            if (rounded > 255) return 255;
            return (byte)rounded;
        }
    }
}
