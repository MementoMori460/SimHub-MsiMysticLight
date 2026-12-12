using GameReaderCommon;
using SimHub.Plugins;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SimHub.MsiMysticLight
{
    [PluginDescription("Controls MSI Mystic Light motherboard RGB/ARGB LEDs from live SimHub RPM telemetry via direct USB HID")]
    [PluginAuthor("Custom")]
    [PluginName("MSI Mystic Light RPM")]
    public class MsiMysticLightPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public MsiMysticLightSettings Settings { get; private set; }
        public MysticLightWorker Worker { get; private set; }
        public PluginManager PluginManager { get; set; }

        public string LeftMenuTitle => "MSI Mystic Light";
        public ImageSource PictureIcon { get; } = CreateMenuIcon();

        public void Init(PluginManager pluginManager)
        {
            SimHub.Logging.Current.Info("[MSI Mystic Light] Starting plugin...");
            Settings = this.ReadCommonSettings<MsiMysticLightSettings>("GeneralSettings", () => new MsiMysticLightSettings());
            if (Settings.SelectedZoneKeys == null)
            {
                Settings.SelectedZoneKeys = new System.Collections.Generic.List<string>();
            }

            Worker = new MysticLightWorker(Settings);

            this.AttachDelegate("Connected", () => Worker?.IsConnected ?? false);
            this.AttachDelegate("ActiveRpmPercent", () => Worker?.ActiveRpmPercent ?? 0.0);
            this.AttachDelegate("CurrentColorHex", () => Worker?.CurrentColorHex ?? "#000000");
            this.AttachDelegate("StatusMessage", () => Worker?.StatusMessage ?? string.Empty);
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            if (Worker == null) return;

            bool running = data.GameRunning && data.NewData != null;
            if (!running)
            {
                Worker.UpdateTelemetry(false, 0.0, 0.0, false);
                return;
            }

            double rpmPercent = 0.0;
            if (data.NewData.CarSettings_CurrentDisplayedRPMPercent > 0)
            {
                rpmPercent = data.NewData.CarSettings_CurrentDisplayedRPMPercent;
            }
            else if (data.NewData.MaxRpm > 0)
            {
                rpmPercent = Math.Min(100.0, Math.Max(0.0, (data.NewData.Rpms / data.NewData.MaxRpm) * 100.0));
            }

            bool redline = data.NewData.CarSettings_RPMRedLineReached > 0;
            Worker.UpdateTelemetry(true, data.NewData.Rpms, rpmPercent, redline);
        }

        public void End(PluginManager pluginManager)
        {
            try
            {
                Worker?.Dispose();
                Worker = null;
            }
            finally
            {
                if (Settings != null)
                {
                    this.SaveCommonSettings("GeneralSettings", Settings);
                }
            }
        }

        public Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new SettingsControl(this);
        }

        public void SaveSettingsNow()
        {
            if (Settings != null)
            {
                this.SaveCommonSettings("GeneralSettings", Settings);
            }
        }

        private static ImageSource CreateMenuIcon()
        {
            var group = new DrawingGroup();
            var whiteBrush = Brushes.White;
            var pen = new Pen(whiteBrush, 2.0)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };

            // Outer tachometer arc
            var arcGeom = new PathGeometry();
            var fig = new PathFigure { StartPoint = new Point(4, 18), IsClosed = false };
            fig.Segments.Add(new ArcSegment(new Point(20, 18), new Size(9.5, 9.5), 0, true, SweepDirection.Clockwise, true));
            arcGeom.Figures.Add(fig);
            group.Children.Add(new GeometryDrawing(null, pen, arcGeom));

            // Needle pointing toward high RPM
            var needleGeom = new LineGeometry(new Point(12, 16), new Point(17.5, 9.5));
            group.Children.Add(new GeometryDrawing(null, pen, needleGeom));

            // Center dot
            var dotGeom = new EllipseGeometry(new Point(12, 16), 2.0, 2.0);
            group.Children.Add(new GeometryDrawing(whiteBrush, null, dotGeom));

            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
