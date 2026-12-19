using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class LiveView : UserControl
{
    public LiveView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is LiveViewModel old)
        {
            old.SampleAdded -= OnSampleAdded;
            old.Cleared -= OnCleared;
        }

        if (e.NewValue is LiveViewModel current)
        {
            current.SampleAdded += OnSampleAdded;
            current.Cleared += OnCleared;
        }
    }

    private void OnSampleAdded(double rx, double tx) => Chart.Add(rx, tx);

    private void OnCleared()
    {
        Chart.Reset();
        ProcessList.SelectedItem = null;
    }
}
