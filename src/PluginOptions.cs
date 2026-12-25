using System.ComponentModel;
using Emby.Web.GenericEdit;

namespace Emby.DvFelDetector
{
    public class PluginOptions : EditableOptionsBase
    {
        public override string EditorTitle => "Dolby Vision FEL Detector";

        public override string EditorDescription =>
            "Detects true Dolby Vision Profile 7 Full Enhancement Layer (FEL) vs. Minimal Enhancement Layer (MEL) by inspecting the HEVC RPU header (disable_residual_flag), tags matching items, and optionally marks the Video stream title.";

        [DisplayName("Show P7 FEL directly in the Video header line")]
        [Description("Appends '(P7 FEL)' (and '(P7 MEL)' when MEL tagging is enabled) directly to the Video DisplayTitle on the movie/episode page (e.g. '4K Dolby Vision HEVC (P7 FEL)') without touching Genres.")]
        public bool ShowInVideoTitle { get; set; } = true;

        [DisplayName("Also add DV-FEL to Genres (optional)")]
        [Description("Disabled by default. When unchecked, any previously added DV-FEL/DV-MEL Genre entries are automatically cleaned up on the next scan.")]
        public bool ShowFelInGenres { get; set; } = false;

        [DisplayName("Tag name for Dolby Vision P7 FEL")]
        [Description("Tag added to movies and episodes that contain a true Profile 7 FEL residual layer (disable_residual_flag = 0).")]
        public string FelTagName { get; set; } = "DV-FEL";

        [DisplayName("Also tag Dolby Vision P7 MEL items")]
        [Description("When enabled, also tags Profile 7 MEL items (disable_residual_flag = 1) so you can distinguish confirmed MEL releases from unscanned ones.")]
        public bool TagMelItems { get; set; } = false;

        [DisplayName("Tag name for Dolby Vision P7 MEL")]
        [Description("Tag added to Profile 7 MEL items when 'Also tag Dolby Vision P7 MEL items' is enabled.")]
        public string MelTagName { get; set; } = "DV-MEL";

        [DisplayName("Also tag PGS-only / VobSub-only items")]
        [Description("When enabled, tags Dolby Vision items that have graphical subtitles but no text subtitles (SRT/ASS/VTT), distinguishing between PGS and VobSub.")]
        public bool TagGraphicalSubOnlyItems { get; set; } = false;

        [DisplayName("Tag name for PGS-only items")]
        [Description("Tag added when an item has PGS subtitles and no text subtitles.")]
        public string PgsOnlyTagName { get; set; } = "PGS-Only";

        [DisplayName("Tag name for VobSub-only items")]
        [Description("Tag added when an item has VobSub/DVD subtitles and no text subtitles.")]
        public string VobSubOnlyTagName { get; set; } = "VobSub-Only";

        [DisplayName("Automatically scan newly added items")]
        [Description("Automatically checks newly imported Dolby Vision Profile 7 movies and episodes in the background.")]
        public bool AutoScanOnLibraryAdd { get; set; } = true;

        [DisplayName("Max megabytes to inspect per file")]
        [Description("How many megabytes from the start of each Profile 7 video file to scan for the first Dolby Vision RPU NAL unit (default: 8 MB).")]
        public int MaxScanMegabytes { get; set; } = 8;
    }
}
