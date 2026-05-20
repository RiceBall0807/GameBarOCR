using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Capture;

namespace GameBarOCR.Backend
{
    class Program
    {
        static async Task Main(string[] args)
        {
            Console.WriteLine("====== GameBar OCR 翻譯後台 (真實 OCR 版) ======");
            
            // 1. 初始化 IPC
            var ipcServer = new LocalIpcServer();
            ipcServer.Start();

            // 新增：初始化翻譯服務
            var translationService = new TranslationService();
            string currentTargetLang = "zh-TW"; // 預設翻繁中

            // 初始化防抖機制 (提高至 800ms)
            var debouncer = new TextDebouncer(800);
            debouncer.OnTextStable += async (stableText) => 
            {
                Console.WriteLine($"\n[防抖完成] 確認擷取文字長度: {stableText.Length}");
                Console.WriteLine($"[翻譯] 正在向 Google 請求翻譯...");
                
                string translatedText = await translationService.TranslateAsync(stableText, currentTargetLang);
                Console.WriteLine($"[翻譯完成] {translatedText}\n");
                
                // 【需求更新】單純回傳翻譯結果，不附加原文
                await ipcServer.SendMessageAsync(translatedText);
            };

            // 3. 初始化 OCR 服務
            var ocrService = new OcrService();
            string tessDataPath = Path.Combine(Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory)!.Parent!.Parent!.Parent!.Parent!.FullName, "tessdata");
            Console.WriteLine($"[設定] 語言庫目錄: {tessDataPath}");
            await ocrService.InitializeAsync(tessDataPath, "eng"); // 預設先抓英文

            // IPC 語言變更事件
            ipcServer.OnLanguageChanged += async (sourceLang, targetLang) => {
                currentTargetLang = targetLang;
                await ocrService.SetLanguageAsync(sourceLang);
                Console.WriteLine($"[設定變更] 新抓取語言: {sourceLang}, 新翻譯語言: {targetLang}");
            };

            // 4. 初始化螢幕擷取
            using var captureService = new ScreenCaptureService();

            // 適度降低擷取與辨識速度，降低電腦效能負擔 (原本 500ms，改為 1200ms)
            DateTime lastOcrTime = DateTime.MinValue;
            TimeSpan ocrInterval = TimeSpan.FromMilliseconds(1200);


            captureService.OnRegionCaptured += (Bitmap bmp) =>
            {
                if (DateTime.Now - lastOcrTime > ocrInterval)
                {
                    lastOcrTime = DateTime.Now;
                    
                    // 為了除錯，我們把截下來的圖片存起來看看
                    try {
                        string debugPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug_capture.png");
                        bmp.Save(debugPath, System.Drawing.Imaging.ImageFormat.Png);
                        Console.WriteLine($"[除錯] 截圖已儲存至 {debugPath}");
                    } catch { }

                    // 為了不阻塞 UI/截圖執行緒，我們把 OCR 放進背景跑
                    Task.Run(() => 
                    {
                        string text = ocrService.RecognizeText(bmp);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            Console.WriteLine($"[OCR 即時輸出] {text.Replace("\n", " ").Substring(0, Math.Min(text.Length, 30))}...");
                            debouncer.ProcessNewOcrResult(text);
                        }
                    });
                }
            };

            // 當收到前端傳來的範圍更新事件時
            ipcServer.OnRegionChanged += (rect) => {
                Console.WriteLine($"[IPC] 收到前端新擷取範圍: {rect}");
                captureService.UpdateRegion(rect);
            };

            Console.WriteLine("[擷取] 準備擷取 主螢幕 的左上角區域...");
            IntPtr hmon = WindowCaptureHelper.GetPrimaryMonitorHandle();
            GraphicsCaptureItem captureItem = WindowCaptureHelper.CreateItemForMonitor(hmon);
            
            // 初始化給一個預設範圍，之後會被前端立刻覆蓋
            Rectangle cropRegion = new Rectangle(0, 0, 500, 200);
            captureService.StartCapture(captureItem, cropRegion);
            Console.WriteLine("[擷取] 正在背景執行截圖與 OCR 分析...");

            Console.WriteLine("按下 Enter 退出程式...");
            Console.ReadLine();

            captureService.StopCapture();
            ipcServer.Stop();
        }
    }
}


