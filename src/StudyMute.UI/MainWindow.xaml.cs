using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using StudyMute.UI.ViewModels;

namespace StudyMute.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Closing += OnMainWindowClosing;
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            // Execute Dispose here so Volume Control and Subscriptions are torn down
            // synchronously before the OS begins taking down window handles and COM threads
            vm.Dispose(); 
        }
    }

    // ─── Auto-scroll log to bottom whenever a new entry is appended ──────────

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldVm)
            ((INotifyCollectionChanged)oldVm.LogEntries).CollectionChanged -= OnLogCollectionChanged;

        if (e.NewValue is MainViewModel newVm)
            ((INotifyCollectionChanged)newVm.LogEntries).CollectionChanged += OnLogCollectionChanged;
    }

    private void OnLogCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
            LogScroller.ScrollToBottom();
    }
}
