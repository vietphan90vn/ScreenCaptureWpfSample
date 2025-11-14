using CaptureDemo.Lib;
using System.Windows;
using System.Windows.Media.Imaging;

namespace CaptureDemo
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private WindowCaptureService _captureService;
        public MainWindow()
        {
            InitializeComponent();
            _captureService = new WindowCaptureService();
            _captureService.FrameArrived += Capture_FrameArrived;
        }

        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            await _captureService.PickAndStartCaptureAsync();
        }

        private void Capture_FrameArrived(object? sender, BitmapSource e)
        {
            Dispatcher.Invoke(() => CapturedImage.Source = e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _captureService.Dispose();
            base.OnClosed(e);
        }
    }
}