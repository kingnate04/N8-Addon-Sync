using System.Windows;

public partial class ConflictWindow : Window
{
    public bool KeepLocal { get; private set; }

    internal ConflictWindow(PullConflict conflict)
    {
        InitializeComponent();
        FileName.Text = conflict.File;
        Incoming.Content = "Use " + conflict.Source;
        Incoming.ToolTip = conflict.Source;
        Details.Text = $"Both sides changed this file. Choose the whole file from your work or from {conflict.Source}.";
        if (conflict.LocalDeleted) Details.Text = "You deleted this file. Keep mine preserves the deletion.";
        if (conflict.IncomingDeleted) Details.Text = $"{conflict.Source} deleted this file. Use {conflict.Source} removes it.";
    }

    void KeepMine(object sender, RoutedEventArgs args)
    {
        KeepLocal = true;
        DialogResult = true;
    }

    void UseIncoming(object sender, RoutedEventArgs args) => DialogResult = true;
}
