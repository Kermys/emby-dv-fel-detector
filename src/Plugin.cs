using System;
using System.IO;
using MediaBrowser.Common;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Drawing;

namespace Emby.DvFelDetector
{
    public class Plugin : BasePluginSimpleUI<PluginOptions>, IHasThumbImage
    {
        public static Plugin Instance { get; private set; }

        public Plugin(IApplicationHost applicationHost)
            : base(applicationHost)
        {
            Instance = this;
        }

        public override Guid Id => new Guid("c4b91e72-5a38-4d19-9f06-8e2c7b4a1d93");

        public override string Name => "Dolby Vision FEL Detector";

        public override string Description =>
            "Automatically detects Dolby Vision Profile 7 FEL vs. MEL streams by parsing the HEVC RPU header and tags items in your Emby library.";

        public PluginOptions CurrentOptions => GetOptions();

        public Stream GetThumbImage()
        {
            var type = GetType();
            return type.Assembly.GetManifestResourceStream(type.Namespace + ".thumb.png");
        }

        public ImageFormat ThumbImageFormat => ImageFormat.Png;
    }
}
