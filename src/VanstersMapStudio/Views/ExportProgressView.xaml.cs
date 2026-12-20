using System;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class ExportProgressView : UserControl
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(200)
    };

    public ExportProgressView(ExportProgress progress)
    {
        InitializeComponent();
        CancelButton.Click += (_, _) =>
        {
            progress.RequestCancel();
            Refresh();
        };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => _timer.Stop();

        void Refresh()
        {
            var reading = progress.Read();
            DataContext = new ExportProgressViewModel(reading);
            if (reading.Ended) _timer.Stop();
            else if (!_timer.IsEnabled) _timer.Start();
        }
    }
}
