using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Emby.DvFelDetector
{
    public class DvFelScanTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly ILogger _logger;
        private readonly DvFelScanner _scanner;

        public DvFelScanTask(ILibraryManager libraryManager, IItemRepository itemRepository, ILogManager logManager)
        {
            _libraryManager = libraryManager;
            _logger = logManager.GetLogger("DvFelDetector");
            _scanner = new DvFelScanner(libraryManager, itemRepository, _logger);
        }

        public string Name => "Scan Dolby Vision Profile 7 (FEL / MEL)";

        public string Key => "DvFelDetectorScanTask";

        public string Description =>
            "Scans all Dolby Vision items in your Emby library and tags Profile 7 FEL (and optionally MEL / PGS-only) releases.";

        public string Category => "Library";

        public Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var options = Plugin.Instance?.CurrentOptions ?? new PluginOptions();
            var query = new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = new[] { "Movie", "Episode" },
                ExtendedVideoTypes = new[] { ExtendedVideoTypes.DolbyVision }
            };

            var items = _libraryManager.GetItemList(query, cancellationToken);
            _logger.Info("DvFelDetector: scanning {0} Dolby Vision item(s)...", items.Length);

            int updated = 0;
            for (int i = 0; i < items.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (_scanner.ProcessItem(items[i], options))
                    {
                        updated++;
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: error scanning {0}: {1}", items[i]?.Name ?? "?", ex.Message);
                }

                if (items.Length > 0)
                {
                    progress?.Report(((double)(i + 1) / items.Length) * 100.0);
                }
            }

            _logger.Info("DvFelDetector: scan finished. Inspected {0} Dolby Vision item(s), updated tags on {1}.", items.Length, updated);
            progress?.Report(100.0);
            return Task.CompletedTask;
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerDaily,
                    TimeOfDayTicks = TimeSpan.FromHours(4).Ticks
                }
            };
        }
    }
}
