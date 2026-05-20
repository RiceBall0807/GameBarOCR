using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameBarOCR.Backend
{
    public class TextDebouncer
    {
        private string _lastStableHash = string.Empty;
        private CancellationTokenSource? _debounceCts;
        private readonly int _debounceMilliseconds;

        // 當文字穩定後觸發的事件，帶有穩定後的文字內容
        public event Action<string>? OnTextStable;

        public TextDebouncer(int debounceMilliseconds = 500)
        {
            _debounceMilliseconds = debounceMilliseconds;
        }

        public void ProcessNewOcrResult(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return;

            string currentHash = GetHashString(rawText);

            // 若本次結果與上一次正式確認的結果相同，則直接忽略
            if (currentHash == _lastStableHash)
            {
                return;
            }

            // 取消正在進行中的等待（如果有的話）
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();

            try
            {
                // 因為我們不需要等待它執行完畢才處理下一個，而是讓它在背景執行
                _ = DelayAndProcessAsync(rawText, currentHash, _debounceCts.Token);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TextDebouncer] 發生錯誤: {ex.Message}");
            }
        }

        private async Task DelayAndProcessAsync(string text, string hash, CancellationToken cancellationToken)
        {
            try
            {
                // 在這裡等待指定的防抖時間
                await Task.Delay(_debounceMilliseconds, cancellationToken);

                // 如果到了這裡還沒有被 Cancel()，代表在防抖期間內文字都沒有再變化
                _lastStableHash = hash;
                
                // 觸發事件（例如：呼叫 DeepL / OpenAI 進行翻譯）
                OnTextStable?.Invoke(text);
            }
            catch (TaskCanceledException)
            {
                // 等待期間中斷 (因為有新的文字進來了)，忽略此異常
            }
        }

        private static string GetHashString(string input)
        {
            using (SHA256 sha256Hash = SHA256.Create())
            {
                byte[] bytes = sha256Hash.ComputeHash(Encoding.UTF8.GetBytes(input));
                StringBuilder builder = new StringBuilder();
                for (int i = 0; i < bytes.Length; i++)
                {
                    builder.Append(bytes[i].ToString("x2"));
                }
                return builder.ToString();
            }
        }
    }
}
