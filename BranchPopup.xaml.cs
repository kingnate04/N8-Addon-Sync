using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

public partial class BranchPopup : Window
{
    readonly Action open;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(9) };

    internal BranchPopup(string mod, BranchNotice[] changes, Action open)
    {
        InitializeComponent();
        this.open = open;
        ModName.Text = mod;
        var first = changes[0];
        EventName.Text = changes.Length == 1
            ? (first.NewBranch ? "New branch" : "New push") + "  •  " + first.Name
            : $"{changes.Length} branches updated";
        Summary.Text = changes.Length == 1
            ? (string.IsNullOrWhiteSpace(first.Subject) ? "Commit " + first.Commit[..8] : first.Subject)
            : string.Join("  •  ", changes.Take(3).Select(item => item.Name)) +
                (changes.Length > 3 ? $"  +{changes.Length - 3} more" : "");
        ContentRendered += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 18;
            Top = area.Bottom - ActualHeight - 18;
            timer.Start();
        };
        timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        Closed += (_, _) => timer.Stop();
    }

    void Dismiss(object sender, RoutedEventArgs args) => Close();

    void OpenBranches(object sender, RoutedEventArgs args)
    {
        Close();
        open();
    }
}
