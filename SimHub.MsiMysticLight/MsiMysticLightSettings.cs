using System.Collections.Generic;

namespace SimHub.MsiMysticLight
{
    public enum IdleBehavior
    {
        RestoreOriginal = 0,
        IdleColor = 1,
        Off = 2
    }

    public class MsiMysticLightSettings
    {
        public bool Enabled { get; set; } = true;

        public double StartPercent { get; set; } = 40.0;
        public double MidPercent { get; set; } = 72.0;
        public double RedlinePercent { get; set; } = 92.0;

        public double BrightnessPercent { get; set; } = 100.0;
        public int UpdateRateHz { get; set; } = 30;

        public bool RedlineFlashEnabled { get; set; } = true;
        public int FlashIntervalMs { get; set; } = 100;

        public IdleBehavior IdleBehavior { get; set; } = IdleBehavior.RestoreOriginal;

        public int IdleR { get; set; } = 0;
        public int IdleG { get; set; } = 80;
        public int IdleB { get; set; } = 255;

        public int LowR { get; set; } = 0;
        public int LowG { get; set; } = 255;
        public int LowB { get; set; } = 0;

        public int MidR { get; set; } = 255;
        public int MidG { get; set; } = 220;
        public int MidB { get; set; } = 0;

        public int HighR { get; set; } = 255;
        public int HighG { get; set; } = 0;
        public int HighB { get; set; } = 0;

        public int FlashR { get; set; } = 255;
        public int FlashG { get; set; } = 0;
        public int FlashB { get; set; } = 0;

        public List<string> SelectedZoneKeys { get; set; } = new List<string>();
        public bool HasUserZoneSelection { get; set; } = false;
    }
}
