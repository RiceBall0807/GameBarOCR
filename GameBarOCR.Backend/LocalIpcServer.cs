using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;

namespace GameBarOCR.Backend
{
    public class LocalIpcServer
    {
        private const string PipeName = "GameBarOCR_TranslatedTextPipe";
        private NamedPipeServerStream? _pipeServer;
        private CancellationTokenSource? _cts;

        public event Action<Rectangle>? OnRegionChanged;
        public event Action<string, string>? OnLanguageChanged;

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _ = RunServerAsync(_cts.Token);
            Console.WriteLine("[IPC] 伺服器已啟動，等待前端連線...");
        }

        private async Task RunServerAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    _pipeServer = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await _pipeServer.WaitForConnectionAsync(token);
                    Console.WriteLine("[IPC] 前端已連線!");

                    byte[] buffer = new byte[256];
                    while (_pipeServer.IsConnected && !token.IsCancellationRequested)
                    {
                        int bytesRead = await _pipeServer.ReadAsync(buffer, 0, buffer.Length, token);
                        if (bytesRead == 0) 
                        {
                            Console.WriteLine("[IPC] 前端連線斷開，後端將隨之完全關閉...");
                            Environment.Exit(0);
                            break;
                        }
                        
                        string msg = Encoding.UTF8.GetString(buffer, 0, bytesRead).Replace("\0", "");
                        if (msg == "EXIT")
                        {
                            Console.WriteLine("[IPC] 收到前端關閉指令，後端將隨之完全關閉...");
                            Environment.Exit(0);
                        }
                        else if (msg.StartsWith("REGION:"))
                        {
                            var parts = msg.Substring(7).Split(',');
                            if (parts.Length == 4 && 
                                int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y) &&
                                int.TryParse(parts[2], out int w) && int.TryParse(parts[3], out int h))
                            {
                                OnRegionChanged?.Invoke(new Rectangle(x, y, w, h));
                            }
                        }
                        else if (msg.StartsWith("LANG:"))
                        {
                            var parts = msg.Substring(5).Split(',');
                            if (parts.Length == 2)
                            {
                                OnLanguageChanged?.Invoke(parts[0], parts[1]);
                            }
                        }
                    }
                }
                catch (TaskCanceledException)
                {
                    break; 
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[IPC] 錯誤: {ex.Message}");
                }
                finally
                {
                    _pipeServer?.Dispose();
                }
            }
        }

        public async Task SendMessageAsync(string message)
        {
            if (_pipeServer != null && _pipeServer.IsConnected)
            {
                try
                {
                    byte[] buffer = Encoding.UTF8.GetBytes(message);
                    await _pipeServer.WriteAsync(buffer, 0, buffer.Length);
                    await _pipeServer.FlushAsync();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[IPC] 傳送訊息失敗: {ex.Message}");
                }
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            _pipeServer?.Dispose();
        }
    }
}
