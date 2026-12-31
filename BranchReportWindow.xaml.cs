using System.Linq;
using System.Windows;

public partial class BranchReportWindow : Window
{
    public string Summary => Status.Text;

    internal BranchReportWindow(State state, BranchReport[] rows, string destination)
    {
        InitializeComponent();
        Project.Text = "Local branch " + state.Branch + "   •   " + destination;
        var own = rows.FirstOrDefault(row => row.Name == state.Branch);
        Status.Text = own == null ? $"No remote branch named {state.Branch}." :
            own.Missing == 0 ? $"{state.Branch} includes all commits from its remote branch." :
            $"{state.Branch} is missing {own.Missing} remote {(own.Missing == 1 ? "commit" : "commits")}. Pull to update it.";
        int outside = rows.Count(row => row.OutsideMain > 0);
        MergeStatus.Text = rows.Any(row => row.Name == "main")
            ? outside == 0 ? "Remote main includes every branch." :
                $"{outside} {(outside == 1 ? "branch has" : "branches have")} commits outside main. Review before merging."
            : "There is no remote main branch to compare against.";
        Results.ItemsSource = rows.Select(row => new
        {
            row.Name, ShortHash = row.Commit[..8], row.Missing, row.OutsideMain,
            Change = row.Updated ? "Updated" : ""
        }).ToArray();
    }
}
