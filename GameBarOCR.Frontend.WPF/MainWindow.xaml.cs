using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace GameBarOCR.Frontend.WPF
{
    public partial class MainWindow : Window
    {
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private NamedPipeClientStream? _pipeClient;
        private Process? _backendProcess;
        private TranslationWindow _translationWindow;

        public MainWindow()
        {
            InitializeComponent();
            
            // 建立並顯示獨立的翻譯視窗
            _translationWindow = new TranslationWindow();
            _translationWindow.Show();
            
            // 綁定視窗位置或大小改變的事件
            this.LocationChanged += Window_LocationOrSizeChanged;
            this.SizeChanged += Window_LocationOrSizeChanged;
            
            // 自動啟動後台
            StartBackendIfNeeded();

            // 啟動背景 IPC 連線任務
            _ = ConnectToBackendAsync();
        }

        private void StartBackendIfNeeded()
        {
            try
            {
                // 先檢查是否已經有在執行的後台
                var existingProcesses = Process.GetProcessesByName("GameBarOCR.Backend");
                if (existingProcesses.Length > 0)
                {
                    _backendProcess = existingProcesses[0];
                    return;
                }

                // 搜尋後台執行檔路徑 (支援發布環境與開發環境)
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string exeName = "GameBarOCR.Backend.exe";
                
                string[] possiblePaths = new[]
                {
                    Path.Combine(baseDir, exeName), // 發布後放在同一資料夾
                    Path.Combine(Directory.GetParent(baseDir)!.Parent!.Parent!.Parent!.Parent!.FullName, "GameBarOCR.Backend", "bin", "Debug", "net8.0-windows10.0.19041.0", exeName) // 開發環境路徑
                };

                foreach (var path in possiblePaths)
                {
                    if (File.Exists(path))
                    {
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = path,
                            UseShellExecute = true, // 顯示 Console 視窗供除錯，未來可改為 false 隱藏
                            WindowStyle = ProcessWindowStyle.Minimized // 預設縮小
                        };
                        _backendProcess = Process.Start(startInfo);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"無法啟動後台服務: {ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Window_LocationOrSizeChanged(object? sender, EventArgs e)
        {
            SendRegionToBackend();
        }

        private async void SendRegionToBackend()
        {
            if (_pipeClient != null && _pipeClient.IsConnected && CaptureBorder != null)
            {
                try
                {
                    // 取得目前的 DPI 縮放比例
                    double dpiX = 1.0;
                    double dpiY = 1.0;
                    var source = PresentationSource.FromVisual(this);
                    if (source != null && source.CompositionTarget != null)
                    {
                        dpiX = source.CompositionTarget.TransformToDevice.M11;
                        dpiY = source.CompositionTarget.TransformToDevice.M22;
                    }

                    // 取得紅框相對於視窗左上角的偏移量
                    Point relativePoint = CaptureBorder.TranslatePoint(new Point(0, 0), this);

                    // 將邏輯座標轉換成實際的硬體物理像素座標，嚴格使用紅框的長寬
                    int x = (int)Math.Max(0, (this.Left + relativePoint.X) * dpiX);
                    int y = (int)Math.Max(0, (this.Top + relativePoint.Y) * dpiY);
                    int w = (int)Math.Max(50, CaptureBorder.ActualWidth * dpiX);
                    int h = (int)Math.Max(50, CaptureBorder.ActualHeight * dpiY);

                    string msg = $"REGION:{x},{y},{w},{h}";
                    byte[] buffer = Encoding.UTF8.GetBytes(msg);
                    await _pipeClient.WriteAsync(buffer, 0, buffer.Length);
                }
                catch { }
            }
        }

        private void CaptureBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // 拖拉紅框移動視窗
            this.DragMove();
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            SettingsPopup.IsOpen = !SettingsPopup.IsOpen;
        }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            this.Opacity = e.NewValue;
            if (_translationWindow != null)
            {
                _translationWindow.Opacity = e.NewValue;
            }
        }

        private void FontSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_translationWindow != null)
                _translationWindow.SetTextSize(e.NewValue);
        }

        private void LangCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_pipeClient != null && _pipeClient.IsConnected && SourceLangCombo != null && TargetLangCombo != null)
            {
                var sourceItem = SourceLangCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
                var targetItem = TargetLangCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
                
                if (sourceItem != null && targetItem != null)
                {
                    string sourceLang = sourceItem.Tag.ToString()!;
                    string targetLang = targetItem.Tag.ToString()!;
                    try
                    {
                        string msg = $"LANG:{sourceLang},{targetLang}";
                        byte[] buffer = Encoding.UTF8.GetBytes(msg);
                        _pipeClient.Write(buffer, 0, buffer.Length);
                    }
                    catch { }
                }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _translationWindow?.Close();
            this.Close();
        }

        private async Task ConnectToBackendAsync()
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                try
                {
                    // 嘗試連線到後台的 Named Pipe
                    _pipeClient = new NamedPipeClientStream(".", "GameBarOCR_TranslatedTextPipe", PipeDirection.InOut, PipeOptions.Asynchronous);
                    
                    UpdateUI("尋找後台服務中...");
                    await _pipeClient.ConnectAsync(_cts.Token);
                    UpdateUI("已連線！請拖拉這個紅色框把文字套起來！");

                    // 確保剛連線後主動發送一次目前的語言設定給後台
                    Dispatcher.Invoke(() =>
                    {
                        if (SourceLangCombo != null && TargetLangCombo != null && 
                            SourceLangCombo.SelectedItem is System.Windows.Controls.ComboBoxItem sourceItem &&
                            TargetLangCombo.SelectedItem is System.Windows.Controls.ComboBoxItem targetItem)
                        {
                            string sourceLang = sourceItem.Tag.ToString()!;
                            string targetLang = targetItem.Tag.ToString()!;
                            string langMsg = $"LANG:{sourceLang},{targetLang}";
                            byte[] langBuffer = Encoding.UTF8.GetBytes(langMsg);
                            _pipeClient.Write(langBuffer, 0, langBuffer.Length);
                            _pipeClient.Flush();
                        }
                    });

                    // 一連線成功就發送一次座標
                    SendRegionToBackend();

                    byte[] buffer = new byte[4096];
                    while (_pipeClient.IsConnected && !_cts.Token.IsCancellationRequested)
                    {
                        int bytesRead = await _pipeClient.ReadAsync(buffer, 0, buffer.Length, _cts.Token);
                        if (bytesRead > 0)
                        {
                            string message = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                            UpdateUI(message);
                        }
                    }
                }
                catch (TaskCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    UpdateUI("與後台連線斷開，重新連線中...");
                }
                finally
                {
                    _pipeClient?.Dispose();
                }

                // 斷線後等待 2 秒再重試
                await Task.Delay(2000, _cts.Token);
            }
        }

        private void UpdateUI(string text)
        {
            // 切換回 UI 執行緒更新畫面
            Dispatcher.Invoke(() =>
            {
                _translationWindow?.UpdateTranslation(text);
            });
        }

        protected override void OnClosed(EventArgs e)
        {
            try 
            {
                // 明確通知後端我們要關閉了
                if (_pipeClient != null && _pipeClient.IsConnected)
                {
                    byte[] exitTask = Encoding.UTF8.GetBytes("EXIT");
                    _pipeClient.Write(exitTask, 0, exitTask.Length);
                    _pipeClient.Flush();
                }
            } 
            catch { }

            try { _cts.Cancel(); } catch { }
            try { _cts.Dispose(); } catch { }
            
            // 嘗試自動關閉後台程式 (針對發布後的 exe 名稱)
            try
            {
                var processes = System.Diagnostics.Process.GetProcessesByName("GameBarOCR.Backend");
                foreach (var p in processes)
                {
                    p.Kill();
                }
            }
            catch { }

            base.OnClosed(e);
            Environment.Exit(0); // 確保前端徹底關閉所有背景執行緒
        }
    }
}

