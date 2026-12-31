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
G("config user.name N8");G("config user.email test@example.invalid");
string db="resourceDatabase.rdb";
Edit(db,"zero\0");G("push -q origin main");G("switch -qc personal");
Edit(db,"local\0");G("push -q origin personal");
void Main(string file,string s){
 G("switch -q main"); Edit(file,s);G("push -q origin main");G("switch -q personal");
}
Main(db,"incoming\0");
File.WriteAllText(db,"unsaved\0");
var r=new Repo(Environment.CurrentDirectory,Console.WriteLine);
r.Pull(r.Inspect(),x=>true);
if(File.ReadAllText(db)!="incoming\0")throw new Exception("db");
File.WriteAllText("new file.txt","added");
try {r.Pull(r.Inspect(),x=>true);throw new Exception("dirty");}catch(Exception e)when(e.Message.StartsWith("Local edits")){}
r.Push(r.Inspect(),"test & \"quoted\"\nline two");
if(r.Inspect().Files.Length!=0)throw new Exception("dirty");
Main("new file.txt","incompatible");
try {r.Pull(r.Inspect(),x=>true);throw new Exception("conflict");}catch(Exception e)when(e.Message.StartsWith("Merge needs")){}
if(File.ReadAllText("new file.txt")!="added")throw new Exception("overwritten");
bool ConfirmMerge(string prompt) => prompt.Contains("personal") && prompt.Contains("hydra");
G("switch -qc hydra main");
Edit("hydra.txt","hydra");
G("push -q origin hydra");
G("switch -q personal");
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
Console.WriteLine("PASS");
