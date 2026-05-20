using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace GameBarOCR.Backend
{
    public class TranslationService
    {
        private static readonly HttpClient _httpClient = new HttpClient();

        public async Task<string> TranslateAsync(string text, string targetLanguage = "zh-TW")
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            
            try
            {
                // 使用 Google Translate 免費公開端點 (適合輕量級/個人使用)
                string url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={targetLanguage}&dt=t&q={Uri.EscapeDataString(text)}";
                
                var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();
                
                string json = await response.Content.ReadAsStringAsync();
                
                // 解析 Google 奇怪的回傳 JSON 陣列結構
                // 格式大概是: [[["翻譯結果1", "原文1"], ["翻譯結果2", "原文2"]], ...]
                using JsonDocument doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                {
                    var chunks = root[0];
                    string fullTranslation = "";
                    
                    foreach (var chunk in chunks.EnumerateArray())
                    {
                        if (chunk.ValueKind == JsonValueKind.Array && chunk.GetArrayLength() > 0)
                        {
                            var translatedPart = chunk[0].GetString();
                            if (!string.IsNullOrEmpty(translatedPart))
                            {
                                fullTranslation += translatedPart;
                            }
                        }
                    }
                    return fullTranslation.Trim();
                }
                
                return "[翻譯解析失敗: API格式未知]";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[翻譯網路錯誤] {ex.Message}");
                return $"[翻譯錯誤]\n(請檢查網路或稍後再試)";
            }
        }
    }
}