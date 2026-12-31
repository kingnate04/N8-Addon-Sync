using System.Windows;

public partial class IdentityWindow : Window
{
    public string AuthorName => NameBox.Text.Trim();
    public string AuthorEmail => EmailBox.Text.Trim();
    public IdentityWindow(string repo)
    {
        InitializeComponent();
        Intro.Text = $"Git needs your name and email to create a commit. These details will be saved only for {repo}.";
        Loaded += (_, _) => NameBox.Focus();
    }
    void Save(object sender, RoutedEventArgs args) => DialogResult = true;
}
