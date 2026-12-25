using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;

namespace Emby.DvFelDetector
{
    public class DvFelScanner
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly ILogger _logger;

        private static readonly HashSet<string> PgsSubCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pgssub", "hdmv_pgs_subtitle"
        };

        private static readonly HashSet<string> VobSubCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dvdsub", "dvd_subtitle", "vobsub"
        };

        private static readonly HashSet<string> TextSubCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "subrip", "srt", "ass", "ssa", "webvtt", "vtt", "mov_text", "tx3g", "text"
        };

        public DvFelScanner(ILibraryManager libraryManager, IItemRepository itemRepository, ILogger logger)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _logger = logger;
        }

        public bool ProcessItem(BaseItem item, PluginOptions options, CancellationToken cancellationToken = default)
        {
            if (item == null || options == null || string.IsNullOrWhiteSpace(item.Path))
            {
                return false;
            }

            var streams = item.GetMediaStreams(cancellationToken);
            if (streams == null || streams.Count == 0)
            {
                return false;
            }

            var videoStream = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
            if (videoStream == null || videoStream.ExtendedVideoType != ExtendedVideoTypes.DolbyVision)
            {
                return false;
            }

            bool metadataChanged = false;
            bool streamTitleChanged = false;
            var currentTags = new List<string>(item.Tags ?? Array.Empty<string>());
            var currentGenres = new List<string>(item.Genres ?? Array.Empty<string>());

            // 1. Profile 7 FEL vs MEL detection
            if (videoStream.ExtendedVideoSubType == ExtendedVideoSubTypes.DoviProfile76)
            {
                var felTag = (options.FelTagName ?? "DV-FEL").Trim();
                var melTag = (options.MelTagName ?? "DV-MEL").Trim();

                var layer = DvRpuAnalyzer.AnalyzeFile(item.Path, options.MaxScanMegabytes);
                _logger.Info("DvFelDetector: {0} -> Profile 7 result: {1}", item.Name, layer);

                if (layer == DvP7LayerType.Fel)
                {
                    if (felTag.Length > 0)
                    {
                        metadataChanged |= EnsureTag(currentTags, felTag);
                        metadataChanged |= options.ShowFelInGenres
                            ? EnsureGenreFirst(currentGenres, felTag)
                            : RemoveTag(currentGenres, felTag);
                    }
                    if (melTag.Length > 0)
                    {
                        metadataChanged |= RemoveTag(currentTags, melTag);
                        metadataChanged |= RemoveTag(currentGenres, melTag);
                    }
                }
                else if (layer == DvP7LayerType.Mel)
                {
                    if (felTag.Length > 0)
                    {
                        metadataChanged |= RemoveTag(currentTags, felTag);
                        metadataChanged |= RemoveTag(currentGenres, felTag);
                    }
                    if (options.TagMelItems && melTag.Length > 0)
                    {
                        metadataChanged |= EnsureTag(currentTags, melTag);
                        metadataChanged |= options.ShowFelInGenres
                            ? EnsureGenreFirst(currentGenres, melTag)
                            : RemoveTag(currentGenres, melTag);
                    }
                    else if (melTag.Length > 0)
                    {
                        metadataChanged |= RemoveTag(currentGenres, melTag);
                    }
                }
            }

            // 2. Optional PGS-only / VobSub-only subtitle detection (distinct tags)
            if (options.TagGraphicalSubOnlyItems)
            {
                var pgsTag = (options.PgsOnlyTagName ?? "PGS-Only").Trim();
                var vobTag = (options.VobSubOnlyTagName ?? "VobSub-Only").Trim();

                var subStreams = streams.Where(s => s.Type == MediaStreamType.Subtitle).ToList();
                bool hasPgs = subStreams.Any(s => !string.IsNullOrEmpty(s.Codec) && PgsSubCodecs.Contains(s.Codec));
                bool hasVobSub = subStreams.Any(s => !string.IsNullOrEmpty(s.Codec) && VobSubCodecs.Contains(s.Codec));
                bool hasText = subStreams.Any(s => !string.IsNullOrEmpty(s.Codec) && TextSubCodecs.Contains(s.Codec));

                if (pgsTag.Length > 0)
                {
                    metadataChanged |= (hasPgs && !hasText)
                        ? EnsureTag(currentTags, pgsTag)
                        : RemoveTag(currentTags, pgsTag);
                }

                if (vobTag.Length > 0)
                {
                    metadataChanged |= (hasVobSub && !hasText)
                        ? EnsureTag(currentTags, vobTag)
                        : RemoveTag(currentTags, vobTag);
                }
            }

            if (streamTitleChanged && _itemRepository != null)
            {
                _itemRepository.SaveMediaStreams(item.InternalId, streams, cancellationToken);
                _logger.Info("DvFelDetector: updated video stream title for {0} -> \"{1}\"", item.Name, videoStream.Title);
            }

            if (metadataChanged)
            {
                item.SetTags(currentTags);
                item.Genres = currentGenres.ToArray();
                _libraryManager.UpdateItem(item, item.GetParent(), ItemUpdateType.MetadataEdit);
                _logger.Info("DvFelDetector: updated metadata for {0} -> Tags=[{1}] Genres=[{2}]", item.Name, string.Join(", ", currentTags), string.Join(", ", currentGenres));
            }

            return metadataChanged || streamTitleChanged;
        }

        private static bool UpdateVideoStreamMarker(MediaStream videoStream, string desiredMarker)
        {
            var currentTitle = (videoStream.Title ?? string.Empty).Trim();
            var baseTitle = StripExistingMarkers(currentTitle);

            if (string.IsNullOrEmpty(baseTitle))
            {
                baseTitle = StripExistingMarkers((videoStream.DisplayTitle ?? string.Empty).Trim());
            }

            if (string.IsNullOrEmpty(baseTitle))
            {
                baseTitle = "4K Dolby Vision HEVC";
            }

            var newTitle = string.IsNullOrEmpty(desiredMarker)
                ? baseTitle
                : baseTitle + " " + desiredMarker;

            if (string.Equals(currentTitle, newTitle, StringComparison.Ordinal))
            {
                return false;
            }

            videoStream.Title = newTitle;
            return true;
        }

        private static string StripExistingMarkers(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return string.Empty;
            }

            return title
                .Replace("(P7 FEL)", string.Empty)
                .Replace("(P7 MEL)", string.Empty)
                .Replace("  ", " ")
                .Trim();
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

        private static bool EnsureGenreFirst(List<string> genres, string genre)
        {
            if (genres.Count > 0 && string.Equals(genres[0], genre, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            genres.RemoveAll(g => string.Equals(g, genre, StringComparison.OrdinalIgnoreCase));
            genres.Insert(0, genre);
            return true;
        }

        private static bool RemoveTag(List<string> tags, string tag)
        {
            int removed = tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
            return removed > 0;
        }
    }
}
