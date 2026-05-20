using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Tesseract;

namespace GameBarOCR.Backend
{
    public class OcrService : IDisposable
    {
        private TesseractEngine? _engine;
        private string? _currentDataPath;
        private static readonly HttpClient _httpClient = new HttpClient();
        private readonly object _engineLock = new object();

        // dataPath: tesseract 隤?瑼??冗 (tessdata)
        // language: 靘? "eng", "chi_tra", "jpn"
                public async Task InitializeAsync(string dataPath, string language)
        {
            _currentDataPath = dataPath;
            if (!Directory.Exists(dataPath))
            {
                Directory.CreateDirectory(dataPath);
            }

            var langs = language.Split('+');
            foreach (var lang in langs)
            {
                string filePath = Path.Combine(dataPath, $"{lang}.traineddata");
                if (!File.Exists(filePath))
                {
                    Console.WriteLine($"\n[OCR] Downloading {lang}.traineddata from GitHub...");
                    try
                    {
                        string url = $"https://raw.githubusercontent.com/tesseract-ocr/tessdata_best/main/{lang}.traineddata";
                        byte[] data = await _httpClient.GetByteArrayAsync(url);
                        await File.WriteAllBytesAsync(filePath, data);
                        Console.WriteLine($"[OCR] {lang}.traineddata downloaded!");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[OCR] Download failed: {ex.Message}");
                        throw;
                    }
                }
            }

            lock (_engineLock)
            {
                _engine?.Dispose();
                _engine = new TesseractEngine(dataPath, language, EngineMode.Default);
            }
        }

        public async Task SetLanguageAsync(string language)
        {
            if (_currentDataPath != null)
            {
                try 
                {
                    await InitializeAsync(_currentDataPath, language);
                    Console.WriteLine($"[OCR] 撘?撌脣????隤?: {language}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[OCR] ??隤?憭望?: {ex.Message}");
                }
            }
        }

        public string RecognizeText(Bitmap image)
        {
            lock (_engineLock)
            {
                if (_engine == null) return string.Empty;

                if (image == null) return string.Empty;

                try
                {
                    // 撠?亦? Bitmap ?脰?颲刻?
                    using (var memoryStream = new MemoryStream())
                    {
                        image.Save(memoryStream, System.Drawing.Imaging.ImageFormat.Bmp);
                        byte[] imageBytes = memoryStream.ToArray();
                        using (var pix = Pix.LoadFromMemory(imageBytes))
                        {
                            using (var page = _engine.Process(pix))
                            {
                                var text = page.GetText();
                                return text?.Trim() ?? string.Empty;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[OcrService] 颲刻??航炊: {ex.Message}");
                    return string.Empty;
                }
            } // 蝯? lock
        }

        public void Dispose()
        {
            lock (_engineLock)
            {
                _engine?.Dispose();
            }
        }
    }
}


