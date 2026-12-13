using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using Newtonsoft.Json;

namespace RevitDrawingExport.Server
{
    /// <summary>ExternalEvent 處理器：把背景執行緒收到的指令搬到 Revit 主執行緒執行。</summary>
    public sealed class RevitCommandHandler : IExternalEventHandler
    {
        private sealed class Item
        {
            public CommandRequest Request;
            public TaskCompletionSource<CommandResponse> Tcs;
            public volatile bool Cancelled;
        }

        private readonly ConcurrentQueue<Item> _queue = new ConcurrentQueue<Item>();
        private ExternalEvent _event;

        public void Attach(ExternalEvent ev) { _event = ev; }

        public Task<CommandResponse> RunAsync(CommandRequest req, TimeSpan timeout)
        {
            var item = new Item { Request = req, Tcs = new TaskCompletionSource<CommandResponse>() };
            _queue.Enqueue(item);
            _event.Raise();
            return Task.Run(async () =>
            {
                var done = await Task.WhenAny(item.Tcs.Task, Task.Delay(timeout));
                if (done == item.Tcs.Task) return item.Tcs.Task.Result;
                item.Cancelled = true;
                return new CommandResponse
                {
                    Success = false,
                    RequestId = req.RequestId,
                    Error = "逾時：Revit 主執行緒 " + (int)timeout.TotalSeconds + " 秒內沒有處理（可能有對話框開著或正在忙）",
                };
            });
        }

        public void Execute(UIApplication app)
        {
            Item item;
            while (_queue.TryDequeue(out item))
            {
                if (item.Cancelled)
                {
                    item.Tcs.TrySetResult(new CommandResponse { Success = false, RequestId = item.Request.RequestId, Error = "已逾時取消" });
                    continue;
                }
                CommandResponse resp;
                try { resp = CommandRouter.Execute(app, item.Request); }
                catch (Exception ex)
                {
                    resp = new CommandResponse { Success = false, RequestId = item.Request.RequestId, Error = ex.GetType().Name + ": " + ex.Message };
                }
                item.Tcs.TrySetResult(resp);
            }
        }

        public string GetName() { return "RevitDrawingExport Command Handler"; }
    }

    /// <summary>
    /// 本機服務：只聽 127.0.0.1。同一個 port 同時支援
    ///   (a) WebSocket：收 {CommandName, Parameters, RequestId}，回 {Success, Data, Error, RequestId}（與 RevitMCP 同協定）
    ///   (b) HTTP POST：body 同一份 JSON，回應 body 同一份 JSON；GET / 回簡單狀態（不經 Revit 執行緒）。
    /// 帶 Origin 標頭（瀏覽器）一律 403，避免網頁對本機服務發指令。
    /// port 被占用（例如第二個 Revit）時安靜跳過，不跳視窗。
    /// </summary>
    public sealed class DrawingServer
    {
        private readonly int _port;
        private readonly RevitCommandHandler _handler;
        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(10);

        public int Port { get { return _port; } }
        public bool IsRunning { get; private set; }

        public DrawingServer(int port, RevitCommandHandler handler)
        {
            _port = port;
            _handler = handler;
        }

        /// <summary>啟動；失敗（port 被占等）回傳 false，不丟例外。</summary>
        public bool TryStart()
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add("http://127.0.0.1:" + _port + "/");
                _listener.Start();
                _cts = new CancellationTokenSource();
                IsRunning = true;
                Log.Info("服務已啟動 127.0.0.1:" + _port);
                var loop = Task.Run(() => AcceptLoop(_cts.Token));
                return true;
            }
            catch (Exception ex)
            {
                IsRunning = false;
                Log.Info("服務未啟動（port " + _port + " 可能被占用，已略過）：" + ex.GetType().Name + " " + ex.Message);
                try { if (_listener != null) _listener.Close(); } catch { }
                _listener = null;
                return false;
            }
        }

        public void Stop()
        {
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { if (_listener != null) { _listener.Stop(); _listener.Close(); } } catch { }
            IsRunning = false;
        }

        private async Task AcceptLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }
                var local = ctx;
                Task.Run(async () =>
                {
                    try { await Handle(local, ct); }
                    catch (Exception ex) { Log.Error("連線處理失敗", ex); try { local.Response.Abort(); } catch { } }
                });
            }
        }

        private async Task Handle(HttpListenerContext ctx, CancellationToken ct)
        {
            if (!string.IsNullOrEmpty(ctx.Request.Headers["Origin"]))
            {
                ctx.Response.StatusCode = 403; ctx.Response.Close(); return;
            }
            if (ctx.Request.IsWebSocketRequest)
            {
                var wsCtx = await ctx.AcceptWebSocketAsync(null);
                await WebSocketLoop(wsCtx.WebSocket, ct);
                return;
            }
            if (ctx.Request.HttpMethod == "GET")
            {
                await WriteHttp(ctx, 200, JsonConvert.SerializeObject(new { service = "RevitDrawingExport", version = CommandRouter.Version, port = _port }));
                return;
            }
            if (ctx.Request.HttpMethod != "POST") { ctx.Response.StatusCode = 405; ctx.Response.Close(); return; }
            string body;
            using (var rd = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = await rd.ReadToEndAsync();
            var resp = await Dispatch(body);
            await WriteHttp(ctx, 200, JsonConvert.SerializeObject(resp));
        }

        private static async Task WriteHttp(HttpListenerContext ctx, int status, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            ctx.Response.Close();
        }

        private async Task<CommandResponse> Dispatch(string json)
        {
            CommandRequest req;
            try { req = JsonConvert.DeserializeObject<CommandRequest>(json); }
            catch (Exception ex) { return new CommandResponse { Success = false, Error = "JSON 解析失敗：" + ex.Message }; }
            if (req == null || string.IsNullOrEmpty(req.CommandName))
                return new CommandResponse { Success = false, RequestId = req != null ? req.RequestId : null, Error = "缺少 CommandName" };
            Log.Info("指令 " + req.CommandName + " (" + req.RequestId + ")");
            return await _handler.RunAsync(req, CommandTimeout);
        }

        private async Task WebSocketLoop(WebSocket ws, CancellationToken ct)
        {
            var sendLock = new SemaphoreSlim(1, 1);
            var buffer = new byte[8192];
            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using (var ms = new MemoryStream())
                    {
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                            if (r.MessageType == WebSocketMessageType.Close)
                            {
                                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                                return;
                            }
                            ms.Write(buffer, 0, r.Count);
                            if (ms.Length > 1024 * 1024) throw new InvalidOperationException("訊息過大");
                        } while (!r.EndOfMessage);
                        if (r.MessageType != WebSocketMessageType.Text) continue;
                        string msg = Encoding.UTF8.GetString(ms.ToArray());
                        // 不阻塞接收迴圈；回應以 RequestId 對應
                        var ignored = Task.Run(async () =>
                        {
                            var resp = await Dispatch(msg);
                            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(resp));
                            await sendLock.WaitAsync();
                            try
                            {
                                if (ws.State == WebSocketState.Open)
                                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                            }
                            finally { sendLock.Release(); }
                        });
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Error("WebSocket 錯誤", ex); }
            finally { try { ws.Dispose(); } catch { } }
        }
    }
}
