using System.Windows;

public partial class ConflictWindow : Window
{
    internal ConflictChoice Choice { get; private set; }

    internal ConflictWindow(PullConflict conflict)
    {
        InitializeComponent();
        Heading.Text = conflict.Remaining == 1 ? "Which version should stay?" : $"{conflict.Remaining} conflicts remaining";
        FileName.Text = conflict.File;
        Incoming.Content = "Use " + conflict.Source;
        Incoming.ToolTip = conflict.Source;
        AllIncoming.Content = "Use all from " + conflict.Source;
        AllIncoming.ToolTip = AllIncoming.Content;
        Bulk.Visibility = conflict.Remaining > 1 ? Visibility.Visible : Visibility.Collapsed;
        BulkLabel.Text = $"Apply one choice to all remaining conflicts with {conflict.Source}, including deletions.";
        Details.Text = $"Both sides changed this file. Choose the whole file from your work or from {conflict.Source}.";
        if (conflict.LocalDeleted) Details.Text = "You deleted this file. Keep mine preserves the deletion.";
        if (conflict.IncomingDeleted) Details.Text = $"{conflict.Source} deleted this file. Use {conflict.Source} removes it.";
    }

    void Select(ConflictChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }

    void KeepMine(object sender, RoutedEventArgs args) => Select(ConflictChoice.KeepMine);
    void UseIncoming(object sender, RoutedEventArgs args) => Select(ConflictChoice.UseIncoming);
    void KeepAllMine(object sender, RoutedEventArgs args) => Select(ConflictChoice.KeepAllMine);
    void UseAllIncoming(object sender, RoutedEventArgs args) => Select(ConflictChoice.UseAllIncoming);
}
