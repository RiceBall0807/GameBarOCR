using System.Windows;
using System.Windows.Input;

namespace GameBarOCR.Frontend.WPF
{
    public partial class TranslationWindow : Window
    {
        public TranslationWindow()
        {
            InitializeComponent();
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        public void UpdateTranslation(string text)
        {
            Dispatcher.Invoke(() =>
            {
                TranslationText.Text = text;
            });
        }

        public void SetTextSize(double size)
        {
            Dispatcher.Invoke(() =>
            {
                TranslationText.FontSize = size;
            });
        }
    }
}