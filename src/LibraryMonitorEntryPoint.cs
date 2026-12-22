using System;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Logging;

namespace Emby.DvFelDetector
{
    public class LibraryMonitorEntryPoint : IServerEntryPoint
    {
        private readonly ILibraryManager _libraryManager;
        private readonly ILogger _logger;
        private readonly DvFelScanner _scanner;

        public LibraryMonitorEntryPoint(ILibraryManager libraryManager, ILogManager logManager)
        {
            _libraryManager = libraryManager;
            _logger = logManager.GetLogger("DvFelDetector");
            _scanner = new DvFelScanner(libraryManager, _logger);
        }

        public void Run()
        {
            _libraryManager.ItemAdded += OnItemAdded;
            _logger.Info("DvFelDetector: monitoring library for newly added Dolby Vision Profile 7 items.");
        }

        private void OnItemAdded(object sender, ItemChangeEventArgs e)
        {
            var options = Plugin.Instance?.CurrentOptions;
            if (options == null || !options.AutoScanOnLibraryAdd || e?.Item == null)
            {
                return;
            }

            var item = e.Item;
            _ = Task.Run(async () =>
            {
                try
                {
                    // Brief delay so Emby's initial ffprobe media-stream scan completes first
                    await Task.Delay(5000).ConfigureAwait(false);
                    var fresh = _libraryManager.GetItemById(item.InternalId);
                    if (fresh != null)
                    {
                        _scanner.ProcessItem(fresh, options);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: auto-scan error for {0}: {1}", item.Name ?? "?", ex.Message);
                }
            });
        }

        public void Dispose()
        {
            _libraryManager.ItemAdded -= OnItemAdded;
        }
    }
}
