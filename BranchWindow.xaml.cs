using System.Windows;

public partial class BranchWindow : Window
{
    public string BranchName => NameBox.Text.Trim();

    internal BranchWindow(State state, string destination)
    {
        InitializeComponent();
        SourceLabel.Text = $"Publish a branch on {destination} from {state.Branch} at {state.Head[..8]} and switch to it.\n{state.Pending}\n\nYour uncommitted edits stay local until you push them.";
        Loaded += (_, _) => NameBox.Focus();
    }

    void Create(object sender, RoutedEventArgs args)
    {
        if (BranchName.Length == 0) { NameBox.Focus(); return; }
        DialogResult = true;
    }
}
