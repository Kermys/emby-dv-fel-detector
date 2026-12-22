using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;

namespace Emby.DvFelDetector
{
    public class DvFelScanner
    {
        private readonly ILibraryManager _libraryManager;
        private readonly ILogger _logger;

        private static readonly HashSet<string> GraphicalSubCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pgssub", "hdmv_pgs_subtitle", "dvdsub", "dvd_subtitle", "vobsub", "dvbsub", "dvb_subtitle"
        };

        private static readonly HashSet<string> TextSubCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "subrip", "srt", "ass", "ssa", "webvtt", "vtt", "mov_text", "tx3g", "text"
        };

        public DvFelScanner(ILibraryManager libraryManager, ILogger logger)
        {
            _libraryManager = libraryManager;
            _logger = logger;
        }

        public bool ProcessItem(BaseItem item, PluginOptions options)
        {
            if (item == null || options == null || string.IsNullOrWhiteSpace(item.Path))
            {
                return false;
            }

            var streams = item.GetMediaStreams();
            if (streams == null || streams.Count == 0)
            {
                return false;
            }

            var videoStream = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
            if (videoStream == null || videoStream.ExtendedVideoType != ExtendedVideoTypes.DolbyVision)
            {
                return false;
            }

            bool changed = false;
            var currentTags = new List<string>(item.Tags ?? Array.Empty<string>());

            // 1. Profile 7 FEL vs MEL detection
            if (videoStream.ExtendedVideoSubType == ExtendedVideoSubTypes.DoviProfile76)
            {
                var felTag = (options.FelTagName ?? "DV-FEL").Trim();
                var melTag = (options.MelTagName ?? "DV-MEL").Trim();

                var layer = DvRpuAnalyzer.AnalyzeFile(item.Path, options.MaxScanMegabytes);
                _logger.Info("DvFelDetector: {0} -> Profile 7 result: {1}", item.Name, layer);

                if (layer == DvP7LayerType.Fel && felTag.Length > 0)
                {
                    changed |= EnsureTag(currentTags, felTag);
                    if (melTag.Length > 0)
                    {
                        changed |= RemoveTag(currentTags, melTag);
                    }
                }
                else if (layer == DvP7LayerType.Mel)
                {
                    if (felTag.Length > 0)
                    {
                        changed |= RemoveTag(currentTags, felTag);
                    }
                    if (options.TagMelItems && melTag.Length > 0)
                    {
                        changed |= EnsureTag(currentTags, melTag);
                    }
                }
            }

            // 2. Optional PGS/VobSub-only subtitle detection
            if (options.TagPgsOnlyItems)
            {
                var pgsTag = (options.PgsOnlyTagName ?? "PGS-Only").Trim();
                if (pgsTag.Length > 0)
                {
                    var subStreams = streams.Where(s => s.Type == MediaStreamType.Subtitle).ToList();
                    bool hasGraphical = subStreams.Any(s => !string.IsNullOrEmpty(s.Codec) && GraphicalSubCodecs.Contains(s.Codec));
                    bool hasText = subStreams.Any(s => !string.IsNullOrEmpty(s.Codec) && TextSubCodecs.Contains(s.Codec));

                    if (hasGraphical && !hasText)
                    {
                        changed |= EnsureTag(currentTags, pgsTag);
                    }
                    else
                    {
                        changed |= RemoveTag(currentTags, pgsTag);
                    }
                }
            }

            if (changed)
            {
                item.SetTags(currentTags);
                _libraryManager.UpdateItem(item, item.GetParent(), ItemUpdateType.MetadataEdit);
                _logger.Info("DvFelDetector: updated tags for {0} -> [{1}]", item.Name, string.Join(", ", currentTags));
            }

            return changed;
        }

        private static bool EnsureTag(List<string> tags, string tag)
        {
            if (tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
            tags.Add(tag);
            return true;
        }

        private static bool RemoveTag(List<string> tags, string tag)
        {
            int removed = tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
            return removed > 0;
        }
    }
}
