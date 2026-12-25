using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.MediaInfo;
using MediaBrowser.Model.Services;

namespace Emby.DvFelDetector
{
    public class LibraryMonitorEntryPoint : IServerEntryPoint
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IHttpServer _httpServer;
        private readonly ILogger _logger;
        private readonly DvFelScanner _scanner;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public LibraryMonitorEntryPoint(
            ILibraryManager libraryManager,
            IItemRepository itemRepository,
            IHttpServer httpServer,
            ILogManager logManager)
        {
            _libraryManager = libraryManager;
            _httpServer = httpServer;
            _logger = logManager.GetLogger("DvFelDetector");
            _scanner = new DvFelScanner(libraryManager, itemRepository, _logger);
        }

        public void Run()
        {
            _libraryManager.ItemAdded += OnItemAdded;
            _logger.Info("DvFelDetector: monitoring library for newly added Dolby Vision Profile 7 items.");

            if (!TryHookApiResponses())
            {
                _ = Task.Run(async () =>
                {
                    for (int attempt = 1; attempt <= 15 && !_cts.IsCancellationRequested; attempt++)
                    {
                        try
                        {
                            await Task.Delay(2000, _cts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }

                        if (TryHookApiResponses())
                        {
                            return;
                        }
                    }
                });
            }
        }

        private bool TryHookApiResponses()
        {
            try
            {
                if (_httpServer == null)
                {
                    return false;
                }

                var scProp = _httpServer.GetType().GetProperty("ServiceController", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var serviceController = scProp?.GetValue(_httpServer);
                if (serviceController == null)
                {
                    return false;
                }

                var execMapField = serviceController.GetType().GetField("execMap", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var execMap = execMapField?.GetValue(serviceController) as IDictionary;
                if (execMap == null || execMap.Count == 0)
                {
                    return false;
                }

                int wrapped = 0;
                foreach (DictionaryEntry entry in execMap)
                {
                    var key = entry.Key as string;
                    var serviceMethod = entry.Value;
                    if (string.IsNullOrEmpty(key) || serviceMethod == null)
                    {
                        continue;
                    }

                    bool isGetItem = key.EndsWith(" Get GetItem", StringComparison.OrdinalIgnoreCase) ||
                                     key.IndexOf("UserLibraryService Get GetItem", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isPlaybackInfo = key.IndexOf("GetPostedPlaybackInfo", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!isGetItem && !isPlaybackInfo)
                    {
                        continue;
                    }

                    var actionProp = serviceMethod.GetType().GetProperty("ServiceAction", BindingFlags.Public | BindingFlags.Instance);
                    if (actionProp == null || !actionProp.CanWrite)
                    {
                        continue;
                    }

                    var originalDelegate = actionProp.GetValue(serviceMethod) as Delegate;
                    if (originalDelegate == null || originalDelegate.Target is ApiResponseWrapper)
                    {
                        continue;
                    }

                    var wrapper = new ApiResponseWrapper(originalDelegate, _libraryManager, _logger, isPlaybackInfo);
                    var invokeMethod = typeof(ApiResponseWrapper).GetMethod(nameof(ApiResponseWrapper.Invoke), BindingFlags.Public | BindingFlags.Instance);
                    var wrappedDelegate = Delegate.CreateDelegate(actionProp.PropertyType, wrapper, invokeMethod);
                    actionProp.SetValue(serviceMethod, wrappedDelegate);
                    wrapped++;

                    _logger.Info("DvFelDetector: wrapped ServiceMethod {0} for Video DisplayTitle P7 FEL badge.", key);
                }

                return wrapped > 0;
            }
            catch (Exception ex)
            {
                _logger.Error("DvFelDetector: error hooking API responses (non-fatal): {0}", ex.Message);
                return false;
            }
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
            _cts.Cancel();
            _cts.Dispose();
        }

        private static string GetMarkerForTags(IEnumerable<string> tags, PluginOptions options)
        {
            if (tags == null || options == null)
            {
                return null;
            }

            var felTag = (options.FelTagName ?? "DV-FEL").Trim();
            var melTag = (options.MelTagName ?? "DV-MEL").Trim();

            if (felTag.Length > 0 && tags.Any(t => string.Equals(t, felTag, StringComparison.OrdinalIgnoreCase)))
            {
                return "(P7 FEL)";
            }

            if (options.TagMelItems && melTag.Length > 0 && tags.Any(t => string.Equals(t, melTag, StringComparison.OrdinalIgnoreCase)))
            {
                return "(P7 MEL)";
            }

            return null;
        }

        private static void DecorateDto(BaseItemDto dto, PluginOptions options)
        {
            if (dto == null || options == null || !options.ShowInVideoTitle)
            {
                return;
            }

            var tagList = new List<string>();
            if (dto.Tags != null)
            {
                tagList.AddRange(dto.Tags);
            }
            if (dto.TagItems != null)
            {
                foreach (var ti in dto.TagItems)
                {
                    if (ti != null && !string.IsNullOrEmpty(ti.Name))
                    {
                        tagList.Add(ti.Name);
                    }
                }
            }

            var marker = GetMarkerForTags(tagList, options);
            if (string.IsNullOrEmpty(marker))
            {
                return;
            }

            DecorateStreams(dto.MediaStreams, marker);
            if (dto.MediaSources != null)
            {
                foreach (var ms in dto.MediaSources)
                {
                    DecorateStreams(ms?.MediaStreams, marker);
                }
            }
        }

        private static void DecoratePlaybackInfo(PlaybackInfoResponse response, PlaybackInfoRequest req, ILibraryManager libraryManager, PluginOptions options)
        {
            if (response?.MediaSources == null || req == null || string.IsNullOrEmpty(req.Id) || libraryManager == null || options == null || !options.ShowInVideoTitle)
            {
                return;
            }

            var item = libraryManager.GetItemById(req.Id);
            if (item == null)
            {
                return;
            }

            var marker = GetMarkerForTags(item.Tags, options);
            if (string.IsNullOrEmpty(marker))
            {
                return;
            }

            foreach (var ms in response.MediaSources)
            {
                DecorateStreams(ms?.MediaStreams, marker);
            }
        }

        private static void DecorateStreams(IEnumerable<MediaStream> streams, string marker)
        {
            if (streams == null)
            {
                return;
            }

            foreach (var s in streams)
            {
                if (s == null || s.Type != MediaStreamType.Video)
                {
                    continue;
                }

                var dt = (s.DisplayTitle ?? string.Empty).Trim();
                if (dt.Length > 0 && dt.IndexOf(marker, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    s.DisplayTitle = dt + " " + marker;
                }
            }
        }

        private sealed class ApiResponseWrapper
        {
            private readonly Func<object, object, object> _original;
            private readonly ILibraryManager _libraryManager;
            private readonly ILogger _logger;
            private readonly bool _isPlaybackInfo;

            public ApiResponseWrapper(Delegate originalDelegate, ILibraryManager libraryManager, ILogger logger, bool isPlaybackInfo)
            {
                _libraryManager = libraryManager;
                _logger = logger;
                _isPlaybackInfo = isPlaybackInfo;
                var invokeMethod = originalDelegate.GetType().GetMethod("Invoke");
                _original = (inst, req) => invokeMethod.Invoke(originalDelegate, new[] { inst, req });
            }

            public object Invoke(object instance, object request)
            {
                try
                {
                    if (!_isPlaybackInfo &&
                        instance is BaseApiService api &&
                        api.ResultFactory != null &&
                        !(api.ResultFactory is DecoratingResultFactory))
                    {
                        api.ResultFactory = new DecoratingResultFactory(api.ResultFactory);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: failed to wrap ResultFactory (ignored): {0}", ex.Message);
                }

                var result = _original(instance, request);

                try
                {
                    var options = Plugin.Instance?.CurrentOptions;
                    if (options == null || !options.ShowInVideoTitle)
                    {
                        return result;
                    }

                    if (result is Task<object> objTask)
                    {
                        return DecorateTaskAsync(objTask, request, options);
                    }

                    if (result is Task<PlaybackInfoResponse> pirTask && request is PlaybackInfoRequest pirReq)
                    {
                        return DecoratePlaybackTaskAsync(pirTask, pirReq, options);
                    }

                    ApplyDecoration(result, request, options);
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: ApiResponseWrapper error (ignored): {0}", ex.Message);
                }

                return result;
            }

            private async Task<object> DecorateTaskAsync(Task<object> innerTask, object request, PluginOptions options)
            {
                var obj = await innerTask.ConfigureAwait(false);
                try
                {
                    ApplyDecoration(obj, request, options);
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: DecorateTaskAsync error (ignored): {0}", ex.Message);
                }
                return obj;
            }

            private async Task<PlaybackInfoResponse> DecoratePlaybackTaskAsync(Task<PlaybackInfoResponse> innerTask, PlaybackInfoRequest req, PluginOptions options)
            {
                var resp = await innerTask.ConfigureAwait(false);
                try
                {
                    DecoratePlaybackInfo(resp, req, _libraryManager, options);
                }
                catch (Exception ex)
                {
                    _logger.Error("DvFelDetector: DecoratePlaybackTaskAsync error (ignored): {0}", ex.Message);
                }
                return resp;
            }

            private void ApplyDecoration(object obj, object request, PluginOptions options)
            {
                if (obj is BaseItemDto dto)
                {
                    DecorateDto(dto, options);
                }
                else if (obj is PlaybackInfoResponse pir && request is PlaybackInfoRequest pirReq)
                {
                    DecoratePlaybackInfo(pir, pirReq, _libraryManager, options);
                }
            }
        }

        private sealed class DecoratingResultFactory : IHttpResultFactory
        {
            private readonly IHttpResultFactory _inner;

            public DecoratingResultFactory(IHttpResultFactory inner)
            {
                _inner = inner;
            }

            public object GetResult<T>(IRequest requestContext, T result, IDictionary<string, string> responseHeaders = null)
                where T : class
            {
                if (result is BaseItemDto dto)
                {
                    DecorateDto(dto, Plugin.Instance?.CurrentOptions);
                }
                return _inner.GetResult(requestContext, result, responseHeaders);
            }

            public object GetResult(IRequest requestContext, ReadOnlyMemory<byte> content, string contentType, IDictionary<string, string> responseHeaders = null)
                => _inner.GetResult(requestContext, content, contentType, responseHeaders);

            public object GetResult(IRequest requestContext, Stream content, string contentType, IDictionary<string, string> responseHeaders = null)
                => _inner.GetResult(requestContext, content, contentType, responseHeaders);

            public object GetResult(ReadOnlySpan<char> content, string contentType, IDictionary<string, string> responseHeaders = null)
                => _inner.GetResult(content, contentType, responseHeaders);

            public object GetResult(IRequest requestContext, ReadOnlySpan<char> content, string contentType, IDictionary<string, string> responseHeaders = null)
                => _inner.GetResult(requestContext, content, contentType, responseHeaders);

            public object GetRedirectResult(string url)
                => _inner.GetRedirectResult(url);

            public Task<object> GetStaticResult(IRequest requestContext, Guid cacheKey, DateTimeOffset? lastDateModified, TimeSpan? cacheDuration, string contentType, Func<long, long, CancellationToken, Task<StreamHandler>> contentFactory, IDictionary<string, string> responseHeaders = null, bool isHeadRequest = false)
                => _inner.GetStaticResult(requestContext, cacheKey, lastDateModified, cacheDuration, contentType, contentFactory, responseHeaders, isHeadRequest);

            public Task<object> GetStaticResult(IRequest requestContext, StaticResultOptions options)
                => _inner.GetStaticResult(requestContext, options);

            public Task<object> GetStaticFileResult(IRequest requestContext, string path, FileShareMode fileShare = FileShareMode.Read)
                => _inner.GetStaticFileResult(requestContext, path, fileShare);

            public Task<object> GetStaticFileResult(IRequest requestContext, StaticFileResultOptions options)
                => _inner.GetStaticFileResult(requestContext, options);

            public object GetProgressiveStreamWriterResult(ProgressiveStreamWriterOptions options)
                => _inner.GetProgressiveStreamWriterResult(options);

            public object GetLiveStreamWriter(LiveStreamWriterOptions options)
                => _inner.GetLiveStreamWriter(options);
        }
    }
}
