using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
var root=Path.Combine(Path.GetTempPath(),"N8 test "+Guid.NewGuid());
Directory.CreateDirectory(root);
Directory.SetCurrentDirectory(root);
void G(string args){
 using var p=Process.Start(new ProcessStartInfo("git",args){UseShellExecute=false})!;
 p.WaitForExit();if(p.ExitCode!=0)throw new Exception(args);
}
void Edit(string file,string s){
 File.WriteAllText(file,s);
 G("add .");G("commit -qm change");
}
G("init -q --bare -b main remote.git");
G("clone -q remote.git addon");
Directory.SetCurrentDirectory("addon");
var first = new Repo(Environment.CurrentDirectory, Console.WriteLine);
first.SaveIdentity("N8", "test@example.invalid");
if(first.NeedsIdentity())throw new Exception("Git identity unavailable");
string db="resourceDatabase.rdb";
Edit(db,"zero\0");G("push -q origin main");G("switch -qc personal");
Edit(db,"local\0");G("push -q origin personal");
void Main(string file,string s){
 G("switch -q main"); Edit(file,s);G("push -q origin main");G("switch -q personal");
}
void RemoteEdit(string file, string value)
{
 G("worktree add -q --detach ../incoming origin/personal");
 Directory.SetCurrentDirectory("../incoming");
 Edit(file,value);
 G("push -q origin HEAD:personal");
 Directory.SetCurrentDirectory("../addon");
 G("worktree remove ../incoming");
}
RemoteEdit(db,"incoming\0");
File.WriteAllText(db,"unsaved\0");
var r=new Repo(Environment.CurrentDirectory,Console.WriteLine);
try {r.Pull(r.Inspect(),x=>ConflictChoice.Cancel);throw new Exception("Database conflict was missed");}
catch(OperationCanceledException){}
if(File.ReadAllText(db)!="unsaved\0")throw new Exception("Lost local database");
G("restore resourceDatabase.rdb");
r.Pull(r.Inspect(),x=>ConflictChoice.KeepMine);
if(File.ReadAllText(db)!="incoming\0")throw new Exception("db");
Main("shared-car.txt","new from main");
RemoteEdit("team-car.txt","new from personal");
File.WriteAllText("new file.txt","added");
try {r.SwitchBranch(r.Inspect(),"main");throw new Exception("dirty switch");}
catch(Exception e)when(e.Message.StartsWith("This branch has different commits")){}
if(r.Inspect().Branch!="personal")throw new Exception("switched with edits");
File.WriteAllText("local-car.txt","first version");
G("add local-car.txt");
r.Pull(r.Inspect(),x=>ConflictChoice.KeepMine);
if(r.Inspect().Branch!="personal" || !File.Exists("shared-car.txt") || !File.Exists("team-car.txt") ||
   File.ReadAllText("local-car.txt")!="first version" || File.ReadAllText("new file.txt")!="added")
 throw new Exception("Pull did not preserve cars or include both branches");
File.WriteAllText("local-car.txt","edited after pull");
r.Push(r.Inspect(),"test & \"quoted\"\nline two");
G("diff --exit-code origin/personal HEAD -- local-car.txt");
if(File.ReadAllText("local-car.txt")!="edited after pull")throw new Exception("Stale stash was pushed");
if(r.Inspect().Files.Length!=0)throw new Exception("dirty");
Main("new file.txt","incompatible");
try {r.Pull(r.Inspect());throw new Exception("Expected main conflict");}
catch(Exception e) when(e.Message.StartsWith("Merge needs")){}
if(File.ReadAllText("new file.txt")!="added")throw new Exception("Overwrote personal file");
Edit("conflict.txt","local");
RemoteEdit("conflict.txt","remote");
try {r.Pull(r.Inspect());throw new Exception("conflict");}catch(Exception e)when(e.Message.StartsWith("Merge needs")){}
if(File.ReadAllText("new file.txt")!="added")throw new Exception("overwritten");
bool ConfirmMerge(string prompt) => prompt.Contains("personal") && prompt.Contains("hydra");
G("switch -qc hydra main");
Edit("hydra.txt","hydra");
G("push -qu origin hydra");
G("switch -q personal");
G("branch -d hydra");
var branches = r.Branches(r.Inspect(),true);
if(!branches.Contains("hydra") || branches.Any(name=>name.StartsWith("N8-backup/")))throw new Exception("Branch list");
r.SwitchBranch(r.Inspect(),"hydra");
if(r.Inspect().Branch!="hydra" || !File.Exists("hydra.txt"))throw new Exception("Remote switch");
Edit("branch.txt","hydra only");
r.Push(r.Inspect(),"Test branch push");
G("diff --exit-code origin/hydra HEAD");
r.SwitchBranch(r.Inspect(),"personal");
if(File.Exists("branch.txt"))throw new Exception("Branch files leaked");
try {r.MergeAll(r.Inspect(),"test",ConfirmMerge);throw new Exception("expected conflict");}
catch(Exception e) when(e.Message.StartsWith("Could not merge personal")){}
G("fetch -q origin");
G("diff --exit-code main origin/main");
Main("new file.txt","added");
G("switch -q hydra");
var before = r.Inspect();
r.MergeAll(before,"test",_=>false);
G("fetch -q origin");
G("diff --exit-code main origin/main");
r.MergeAll(before,"test",ConfirmMerge);
G("fetch -q origin");
G("merge-base --is-ancestor origin/personal origin/main");
G("merge-base --is-ancestor origin/hydra origin/main");
if(r.Inspect().Head!=before.Head || r.Inspect().Branch!="hydra" || r.Inspect().Files.Length!=0)
    throw new Exception("Local checkout changed");
r.MergeAll(before,"test",_=>throw new Exception("Already merged"));
var url = Repo.GitHubUrl("https://github.com/owner/My-Mod/tree/hydra");
if(url!="https://github.com/owner/My-Mod.git" || Repo.GitHubUrl(url)!=url)throw new Exception("GitHub link");
foreach (var invalid in new[]{"https://github.com.evil/owner/mod","https://github.com/owner/..","https://github.com/owner/CON.git"})
{
 try {Repo.GitHubUrl(invalid);throw new Exception("Invalid URL accepted");}
 catch(Exception e) when(e.Message.StartsWith("Paste a GitHub")||e.Message.StartsWith("This repository name")){}
}
var addons = new Repo(Path.Combine(root,"Workbench","addons"), Console.WriteLine);
var remote = Path.Combine(root,"remote.git");
var choices = addons.RemoteBranches(remote);
if(choices[0]!="main" || !choices.Contains("hydra"))throw new Exception("Remote branches");
var clone = addons.CloneAddon(remote,"hydra");
if(!File.Exists(Path.Combine(clone,"branch.txt")))throw new Exception("Wrong download branch");
try {addons.CloneAddon(remote,"main");throw new Exception("Duplicate download");}
catch(Exception e) when(e.Message.StartsWith("That folder already exists")){}
var copy = new Repo(clone, Console.WriteLine);
Directory.SetCurrentDirectory(clone);
G("config user.name N8");
G("config user.email test@example.invalid");
G("rm -q --cached resourceDatabase.rdb");
G("commit -qm untrack-database");
var snapshot = copy.Inspect();
var baseCommit = snapshot.Head;
File.WriteAllText(Path.Combine(clone, "resourceDatabase.rdb"), "local database");
File.WriteAllText(Path.Combine(clone, "draft.txt"), "uncommitted work");
File.WriteAllText("branch.txt","staged edit");
G("add branch.txt");
var edits = copy.Inspect().Files;
copy.CreateBranch(snapshot,"props/doors");
var created = copy.Inspect();
if(!created.Files.SequenceEqual(edits) || File.ReadAllText("draft.txt")!="uncommitted work" ||
   File.ReadAllText("branch.txt")!="staged edit" || File.ReadAllText(db)!="local database")
 throw new Exception("Local edits changed");
G("diff --exit-code origin/props/doors HEAD");
G("switch -qc same-commit");
copy.SwitchBranch(copy.Inspect(),"props/doors");
if(!copy.Inspect().Files.SequenceEqual(edits))throw new Exception("Same-commit switch changed edits");
File.Delete("draft.txt");
G("restore --staged --worktree branch.txt");
created = copy.Inspect();
if(created.Branch!="props/doors" || created.Head!=baseCommit || !addons.RemoteBranches(remote).Contains("props/doors"))
 throw new Exception("Branch creation");
try {copy.CreateBranch(created,"main");throw new Exception("Duplicate branch");}
catch(Exception e) when(e.Message.StartsWith("That branch already exists")){}
try {copy.CreateBranch(created,"bad name");throw new Exception("Invalid branch");}
catch(Exception e) when(e.Message.StartsWith("Choose a valid")){}
File.WriteAllText("ordinary.txt","other stash");
G("stash push -qu -m ordinary -- ordinary.txt");
File.WriteAllText("branch.txt","changed on source");
copy.Stash(copy.Inspect());
var queued = new Repo(clone, Console.WriteLine);
var saved = queued.Inspect();
if(saved.Files.Length!=0 || saved.Stash?.Files.Length!=2)throw new Exception("Stash not queued");
queued.SwitchBranch(saved,"hydra");
File.WriteAllText("extra.txt","new edit on target");
var beforeRestore = queued.Inspect();
var restored = queued.RestoreStash(beforeRestore);
if(restored.Stash!=null || restored.Head!=beforeRestore.Head || File.ReadAllText("branch.txt")!="changed on source" ||
   File.ReadAllText(db)!="local database" || File.ReadAllText("extra.txt")!="new edit on target")
 throw new Exception("Restore did not preserve local files");
File.WriteAllText("branch.txt","edited after restore");
queued.Push(queued.Inspect(),"Include restored changes");
if(queued.Inspect().Stash!=null || File.ReadAllText("branch.txt")!="edited after restore" ||
   File.ReadAllText(db)!="local database" || File.Exists("ordinary.txt"))throw new Exception("Wrong stash restored");
G("diff --exit-code origin/hydra HEAD");
G("stash pop -q");
if(!File.Exists("ordinary.txt"))throw new Exception("Unrelated stash lost");
queued.Stash(queued.Inspect());
queued.SwitchBranch(queued.Inspect(),"props/doors");
File.WriteAllText("ordinary.txt","conflicting edit");
try {queued.RestoreStash(queued.Inspect());throw new Exception("Overlapping restore accepted");}
catch(Exception e) when(e.Message.StartsWith("A file has both")){}
try {queued.Push(queued.Inspect(),"blocked");throw new Exception("Overlapping edits accepted");}
catch(Exception e) when(e.Message.StartsWith("A file has both")){}
if(queued.Inspect().Stash==null || File.ReadAllText("ordinary.txt")!="conflicting edit")throw new Exception("Lost edits");
var pendingDelete = queued.Inspect();
File.WriteAllText("separate.txt","unrelated Git stash");
G("stash push -qu -m separate -- separate.txt");
queued.DeleteStash(pendingDelete);
if(queued.Inspect().Stash!=null || File.ReadAllText("ordinary.txt")!="conflicting edit")
 throw new Exception("Stash deletion changed working files");
G("stash pop -q");
if(File.ReadAllText("separate.txt")!="unrelated Git stash")throw new Exception("Unrelated stash deleted");
queued.Stash(queued.Inspect());
try {queued.DeleteStash(pendingDelete);throw new Exception("Stale stash deletion");}
catch(Exception e) when(e.Message.StartsWith("The branch or files changed")){}
if(queued.Inspect().Stash==null)throw new Exception("Replacement stash lost");
File.WriteAllText("ordinary.txt","conflicting edit");
var settingsFolder = Path.Combine(root,"settings");
var settings = new Repo(settingsFolder,Console.WriteLine);
Directory.SetCurrentDirectory(settings.CloneAddon(remote,"props/doors"));
var mod = new Repo(Environment.CurrentDirectory,Console.WriteLine);
G("config user.name N8");
G("config user.email test@example.invalid");
File.WriteAllText(db,"generated");
mod.SetIgnoreDatabase(true);
File.WriteAllText("asset.txt","asset");
mod.Stash(mod.Inspect());
var ignored = mod.Inspect();
if(!ignored.IgnoreDatabase || ignored.Stash?.Files.Length!=1 || !File.Exists(db))throw new Exception("Database stashed");
mod.Push(ignored,"Asset only");
if(!File.Exists(db) || mod.Inspect().Files.Length!=0)throw new Exception("Database missing");
File.WriteAllText(".gitignore","/resourceDatabase.rdb\n");
mod.Push(mod.Inspect(),"Ignore database");
mod.SetIgnoreDatabase(false);
var included = new Repo(Environment.CurrentDirectory,Console.WriteLine).Inspect();
if(included.IgnoreDatabase || !included.Files.Contains("?? "+db))throw new Exception("Database override failed");
mod.Push(included,"Explicit database");
G("cat-file -e HEAD:resourceDatabase.rdb");
mod.SetIgnoreDatabase(true);
File.WriteAllText(db,"local change");
File.WriteAllText("asset.txt","second edit");
mod.Push(mod.Inspect(),"Only asset changes");
if(File.ReadAllText(db)!="local change")throw new Exception("Database overwritten");
G("diff --exit-code HEAD^ HEAD -- resourceDatabase.rdb");
var local = mod.Inspect();
var changes = queued.CheckBranches(queued.Inspect());
var report = changes.Single(branch=>branch.Name=="props/doors");
if(!report.Updated || report.Missing!=4 || report.OutsideMain<=0 || report.Commit!=local.Head)
 throw new Exception("Incorrect remote branch report");
if(changes.Single(branch=>branch.Name=="main").OutsideMain!=0)throw new Exception("Main comparison");
if(queued.CheckBranches(queued.Inspect()).Any(branch=>branch.Updated))throw new Exception("Stale update indicator");
if(queued.Inspect().Stash==null || File.ReadAllText(Path.Combine(clone,"ordinary.txt"))!="conflicting edit")
 throw new Exception("Branch check changed the checkout");
var watching = queued.Inspect();
mod.CreateBranch(mod.Inspect(),"team/props");
if(mod.PollBranches(mod.Inspect()).Length!=0)throw new Exception("Self notification");
var createdNotice = queued.PollBranches(watching).Single();
if(!createdNotice.NewBranch || createdNotice.Name!="team/props" || !queued.Branches(watching,false).Contains("team/props"))
 throw new Exception("New branch alert");
if(queued.PollBranches(watching).Length!=0)throw new Exception("Repeated branch alert");
File.WriteAllText("asset.txt","teammate edit");
mod.Push(mod.Inspect(),"New teammate update");
var pushed = queued.PollBranches(watching).Single();
if(pushed.NewBranch || pushed.Name!="team/props" || pushed.Commit!=mod.Inspect().Head)
 throw new Exception("Push alert");
if(queued.PollBranches(watching).Length!=0 || queued.Inspect().Head!=watching.Head ||
   queued.Inspect().Stash?.Hash!=watching.Stash?.Hash || !queued.Inspect().Files.SequenceEqual(watching.Files))
 throw new Exception("Repeated push alert or changed checkout");
queued.SetBranchNotifications(false);
File.WriteAllText("asset.txt","another teammate edit");
mod.Push(mod.Inspect(),"Muted notification");
if(queued.Inspect().NotifyBranches || queued.PollBranches(queued.Inspect()).Length!=0)
 throw new Exception("Muted notifications");
Directory.SetCurrentDirectory(root);
G("clone -q --single-branch --branch hydra remote.git single");
var single = new Repo(Path.Combine(Environment.CurrentDirectory,"single"), Console.WriteLine);
var singleState = single.Inspect();
if(single.Branches(singleState,false).Length!=1)throw new Exception("Expected a single-branch clone");
single.PollBranches(singleState);
if(!single.Branches(singleState,false).Contains("team/props"))throw new Exception("Single-branch discovery");
single.SwitchBranch(single.Inspect(),"main");
if(single.Inspect().Branch!="main" || single.Inspect().Files.Length!=0)throw new Exception("Single-branch switch");
Directory.SetCurrentDirectory(single.Dir);
G("rev-parse --verify main@{upstream}");
single.CreateBranch(single.Inspect(),"single-new");
G("rev-parse --verify single-new@{upstream}");
Directory.SetCurrentDirectory(root);
G("clone -q --single-branch --branch hydra remote.git muted");
var muted = new Repo(Path.Combine(Environment.CurrentDirectory,"muted"), Console.WriteLine);
muted.SetBranchNotifications(false);
if(!muted.Branches(muted.Inspect(),true).Contains("main"))throw new Exception("Manual branch refresh");
Directory.SetCurrentDirectory(muted.Dir);
G("restore --source=origin/main --staged --worktree -- .");
File.WriteAllText("extra.txt","unrelated edit");
try {muted.SwitchBranch(muted.Inspect(),"main");throw new Exception("Unrelated edits accepted");}
catch(Exception e)when(e.Message.StartsWith("This branch has different commits")){}
File.Delete("extra.txt");
if(muted.Inspect().Files.Length==0)throw new Exception("Missing staged test changes");
muted.SwitchBranch(muted.Inspect(),"main");
if(muted.Inspect().Branch!="main" || muted.Inspect().Files.Length!=0)throw new Exception("Failed switch recovery");
G("rev-parse --verify main@{upstream}");
G("config user.name N8");
G("config user.email test@example.invalid");
Edit("collision.txt","added on main");
G("push -q origin main");
G("switch -q hydra");
var original = muted.Inspect();
File.WriteAllText("collision.txt","my untracked version");
try {muted.Pull(muted.Inspect(),x=>ConflictChoice.Cancel);throw new Exception("Missed untracked collision");}
catch(OperationCanceledException){}
if(muted.Inspect().Head!=original.Head || File.ReadAllText("collision.txt")!="my untracked version")
 throw new Exception("Lost untracked edits");
File.WriteAllText("local extra.txt","keep");
muted.Pull(muted.Inspect(), conflict =>
{
 if(conflict.File==db) return ConflictChoice.UseIncoming;
 if(conflict.Source!="main" || conflict.File!="collision.txt")throw new Exception("Wrong conflict source");
 return ConflictChoice.KeepMine;
});
if(File.ReadAllText("collision.txt")!="my untracked version" || File.ReadAllText("local extra.txt")!="keep" ||
   muted.Inspect().Branch!="hydra" || muted.Inspect().Stash!=null)throw new Exception("Keep mine failed");
G("merge-base --is-ancestor origin/main HEAD");
G("add .");
G("commit -qm local");
G("switch -q main");
Edit("collision.txt","new remote");
Edit("local extra.txt","new remote extra");
G("push -q origin main");
G("switch -q hydra");
var beforeChoices = muted.Inspect();
try {muted.Pull(beforeChoices, conflict => conflict.File=="collision.txt" ? ConflictChoice.KeepMine : ConflictChoice.Cancel);throw new Exception("Failed cancellation");}
catch(OperationCanceledException){}
if(muted.Inspect().Head!=beforeChoices.Head || File.ReadAllText("local extra.txt")!="keep")
 throw new Exception("Cancellation changed committed work");
muted.Pull(beforeChoices, conflict => conflict.File=="collision.txt" ? ConflictChoice.KeepMine : ConflictChoice.UseIncoming);
if(File.ReadAllText("collision.txt")!="my untracked version" || File.ReadAllText("local extra.txt")!="new remote extra" ||
   muted.Inspect().Files.Length!=0)throw new Exception("Mixed choices failed");
G("switch -q main");
Edit("local extra.txt","incoming edit");
G("push -q origin main");
G("switch -q hydra");
File.WriteAllText("local extra.txt","uncommitted edit");
File.WriteAllText("unrelated.txt","untouched work");
muted.Pull(muted.Inspect(), conflict=>ConflictChoice.UseIncoming);
if(File.ReadAllText("local extra.txt")!="incoming edit" || File.ReadAllText("unrelated.txt")!="untouched work" ||
   muted.Inspect().Stash!=null)throw new Exception("Incoming choice failed");
G("stash list");
G("add .");
G("commit -qm local-work");
var bulkFiles = Enumerable.Range(1,100).Select(i=>$"Car {i:D3}.et").ToArray();
foreach (var file in bulkFiles) File.WriteAllText(file,"local");
G("add .");
G("commit -qm local-cars");
G("switch -q main");
foreach (var file in bulkFiles) File.WriteAllText(file,"incoming");
G("add .");
G("commit -qm incoming-cars");
G("push -q origin main");
G("switch -q hydra");
int prompts = 0;
muted.Pull(muted.Inspect(), conflict => {
 if(conflict.Remaining!=100 || conflict.Source!="main") throw new Exception("Bulk conflict scope");
 prompts++;
 return ConflictChoice.KeepAllMine;
});
if(prompts!=1 || bulkFiles.Any(file=>File.ReadAllText(file)!="local"))throw new Exception("Keep all mine");
G("switch -q main");
foreach (var file in bulkFiles) File.WriteAllText(file,"latest");
G("commit -qam latest-cars");
G("push -q origin main");
G("switch -q hydra");
prompts = 0;
muted.Pull(muted.Inspect(), conflict => { prompts++; return ConflictChoice.UseAllIncoming; });
if(prompts!=1 || bulkFiles.Any(file=>File.ReadAllText(file)!="latest"))throw new Exception("Use all from main");
Console.WriteLine("PASS");
