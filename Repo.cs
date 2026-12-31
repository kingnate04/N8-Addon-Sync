using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

record State(string Branch, string Head, string[] Files, string Target, string Remote, string Alias, string Pending);
class Repo(string root, Action<string> log)
{
    public readonly string Dir=root;
    string Run(bool allowFailure, params string[] args)
    {
        var si=new ProcessStartInfo("git.exe") { WorkingDirectory=Dir, UseShellExecute=false,
            CreateNoWindow=true, RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 };
        si.Environment["GIT_TERMINAL_PROMPT"]="0";
        si.Environment["GIT_MERGE_AUTOEDIT"]="no";
        foreach(var a in args) si.ArgumentList.Add(a);
        using var p=Process.Start(si)!;
        var stdout=p.StandardOutput.ReadToEndAsync();
        var stderr=p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        var output=stdout.Result.TrimEnd('\r','\n');
        var err=stderr.Result.Trim();
        if(p.ExitCode==0) return output;
        if(allowFailure) return "";
        var msg=args[0]=="merge-tree" && output.Length>0 ? output : err.Length>0?err:output;
        throw new Exception(Regex.Replace(msg.Length>0?msg:"Git could not complete "+args[0],@"https?://[^/\s]+@", "https://"));
    }
    string Git(params string[] a)=>Run(false,a);
    string Try(params string[] a)=>Run(true,a);
    string Ref(string name)=>Try("rev-parse","--verify","--quiet",name);
    public bool IsRoot()=>Try("rev-parse","--is-inside-work-tree")=="true";
    public State Inspect()
    {
        if(!Directory.Exists(Path.Combine(Dir,".git"))&&!File.Exists(Path.Combine(Dir,".git")))
            throw new Exception("Choose the addon folder containing .git.");
        var branch=Try("symbolic-ref","--short","HEAD");
        if(branch=="") throw new Exception("No active branch. Check the repository in Git Bash.");
        var remotes=Git("remote").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var alias=Try("config","--get","branch."+branch+".remote");
        if(!remotes.Contains(alias)) alias=remotes.Contains("origin")?"origin":remotes.Length==1?remotes[0]:"";
        if(alias==""||alias.StartsWith("-")) throw new Exception("Set a Git remote or tracking branch for this folder first.");
        var remote=Git("remote","get-url","--push","--all",alias);
        if(remote.Contains('\n')||Try("config","--bool","--get","remote."+alias+".mirror")=="true") throw new Exception("Multiple push destinations and mirror remotes need manual review.");
        var gitDir=Git("rev-parse","--absolute-git-dir");
        foreach(var f in new[]{"MERGE_HEAD","CHERRY_PICK_HEAD","REVERT_HEAD","rebase-merge","rebase-apply","BISECT_START","index.lock"})
            if(Path.Exists(Path.Combine(gitDir,f))) throw new Exception("Git is busy ("+f+"). Finish the current operation first.");
        var target=Try("symbolic-ref","--short","refs/remotes/"+alias+"/HEAD");
        if(!target.StartsWith(alias+"/")) target=alias+"/"+(Ref("refs/remotes/"+alias+"/main")!=""?"main":Ref("refs/remotes/"+alias+"/master")!=""?"master":branch);
        var files=Git("-c","core.quotePath=false","status","--porcelain=v1","-z","--untracked-files=all","--no-renames")
            .Split('\0',StringSplitOptions.RemoveEmptyEntries);
        var upstream="refs/remotes/"+alias+"/"+branch;
        var pending=Ref(upstream)==""?"New remote branch":Git("rev-list","--count",upstream+"..HEAD")+" local commits ahead";
        return new(branch,Git("rev-parse","HEAD"),files,target,remote,alias,pending);
    }
    State Check(State expected,bool compareFiles=true)
    {
        var now=Inspect();
        if(expected.Branch!=now.Branch || expected.Head!=now.Head || expected.Remote!=now.Remote || expected.Alias!=now.Alias ||
           (compareFiles&&!now.Files.SequenceEqual(expected.Files)))
            throw new Exception("The branch or files changed. Review the updated list and try again.");
        return now;
    }
    public string[] Branches(State state, bool refresh)
    {
        if (refresh)
        {
            try { Git("fetch", "--no-tags", "--prune", state.Alias); }
            catch (Exception ex) { log("Using cached branches. " + ex.Message); }
        }
        string prefix = "refs/remotes/" + state.Alias + "/";
        const string local = "refs/heads/";
        return Git("for-each-ref", "--format=%(refname)", local, prefix)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(name => name != prefix + "HEAD" && !name.StartsWith(local + "N8-backup/"))
            .Select(name => name.StartsWith(local) ? name[local.Length..] : name[prefix.Length..])
            .Append(state.Branch).Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();
    }
    public void SwitchBranch(State state, string branch)
    {
        Check(state);
        if (state.Files.Length != 0)
            throw new Exception("Save and push or stash your edits before switching branches.");
        if (!Branches(state, false).Contains(branch) || branch.StartsWith('-'))
            throw new Exception("Branch unavailable. Refresh the branch list.");
        if (Ref("refs/heads/" + branch) != "")
        {
            var remote = Try("config", "--get", "branch." + branch + ".remote");
            if (remote != "" && remote != state.Alias)
                throw new Exception("This local branch tracks a different remote. Check its Git settings.");
            Git("switch", "--no-guess", "--no-overwrite-ignore", "--", branch);
        }
        else
        {
            Git("switch", "--no-overwrite-ignore", "--track", "-c", branch,
                "refs/remotes/" + state.Alias + "/" + branch);
        }
        log("Switched to " + branch + ".");
    }
    public void Pull(State state,Func<string,bool> confirm)
    {
        Check(state);
        bool db=state.Files.Length==1 && state.Files[0]==" M resourceDatabase.rdb";
        if(state.Files.Length>0&&!db) throw new Exception("Local edits found. Push or stash them before pulling. No files were replaced.");
        log("Fetching "+state.Alias+"…");
        string source=state.Alias+"/"+state.Branch;
        Git("fetch", "--no-tags", state.Alias, "refs/heads/" + state.Branch + ":refs/remotes/" + source);
        Check(state);
        var incoming=Git("rev-parse","refs/remotes/"+source);
        if(Git("rev-list","--count","HEAD.."+incoming)=="0") { log("Already up to date."); return; }
        log("Checking "+source+" for conflicts…");
        var tree=Try("merge-tree","--write-tree","HEAD",incoming);
        bool resolve=tree=="";
        if(resolve)
        {
            string conflicts;
            try { Git("merge-tree","--write-tree","--name-only","--no-messages","HEAD",incoming); throw new Exception("Retry Pull."); }
            catch(Exception ex){conflicts=ex.Message;}
            var lines=conflicts.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length!=2||lines[1]!="resourceDatabase.rdb"||!Regex.IsMatch(lines[0],"^[a-f0-9]{40,64}$"))
                throw new Exception("Merge needs review. No changes from "+source+" were applied.\n"+conflicts);
            if(!confirm("Only resourceDatabase.rdb conflicts with "+source+". Use its copy and keep a local backup of your branch?")) return;
        }

        if(db&&!confirm("Workbench changed resourceDatabase.rdb. Save that edit in a local Git stash and continue pulling?")) return;
        Check(state);
        var name="N8-backup/"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..5];
        Git("branch",name,"HEAD");
        log("Backup saved as "+name);
        if(db) {Git("stash","push","-m",name,"--","resourceDatabase.rdb"); log("Saved the local database edit in Git stash.");}
        var current=Inspect();
        if(current.Files.Length!=0||current.Branch!=state.Branch) throw new Exception("Working folder changed during Pull. Refresh and try again.");
        log("Merging "+source+" into "+state.Branch+"…");
        try { Git("merge","--no-edit","--no-overwrite-ignore","-m","N8 Merge "+source+" into "+state.Branch,incoming); }
        catch
        {
            if(Ref("MERGE_HEAD")=="") throw;
            try {
                if(!resolve||Git("diff","--name-only","--diff-filter=U")!="resourceDatabase.rdb") throw;
                Git("restore","--source="+incoming,"--staged","--worktree","--","resourceDatabase.rdb");
                Git("commit","--no-edit");
            } catch {Git("merge","--abort"); throw;}
        }

        log("Pull complete. Your local branch is up to date.");
    }
    public void MergeAll(State state, string destination, Func<string,bool> confirm)
    {
        Check(state);
        if (state.Files.Length > 0)
            throw new Exception("Commit or stash local edits before merging.");
        if (Git("remote", "get-url", state.Alias) != state.Remote)
            throw new Exception("Fetch and push destinations differ. Check the remote settings.");

        log("Checking remote branches…");
        string Heads() => Git("ls-remote", "--heads", state.Alias);
        var heads = Heads();
        const string prefix = "refs/heads/";
        var branches = heads.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .ToDictionary(parts => parts[1][prefix.Length..], parts => parts[0]);
        if (!branches.TryGetValue("main", out var result))
            throw new Exception("The remote needs a main branch.");
        var fetch = new[] { "fetch", "--no-tags", "--refmap=", state.Alias };
        Git(fetch.Concat(branches.Keys.Select(name => prefix + name)).ToArray());
        if (Heads() != heads)
            throw new Exception("Remote branches changed. Try again.");
        var sources = branches.Keys.OrderBy(name => name, StringComparer.Ordinal)
            .Where(name => Git("rev-list", "--count", result + ".." + branches[name]) != "0")
            .ToArray();
        if (sources.Length == 0)
        {
            log("All remote branches are already included in main.");
            return;
        }
        if (!confirm($"Merge these remote branches into main and push to {destination}?\n\n" +
            string.Join("\n", sources) + "\n\nOnly pushed commits are included."))
        {
            log("Merge cancelled.");
            return;
        }

        // Build the combined history without switching branches or touching local files.
        foreach (var name in sources)
        {
            var incoming = branches[name];
            log("Merging " + name + " into main…");
            var tree = Try("merge-tree", "--write-tree", result, incoming);
            if (tree == "")
                throw new Exception($"Could not merge {name}. Check for conflicts with the other branches. Nothing was pushed.");
            result = Git("commit-tree", tree, "-p", result, "-p", incoming,
                "-m", $"N8 Merge {name} into main");
        }
        Check(state);
        if (Heads() != heads)
            throw new Exception("Remote branches changed. Review them again.");
        Git("push", "--force-with-lease=refs/heads/main:" + branches["main"],
            state.Alias, result + ":refs/heads/main");
        log("Merge complete. Updated " + state.Alias + "/main. Use Pull to update your local branch.");
    }
    public void Push(State state,string message)
    {
        Check(state);
        if(state.Files.Length>0) {
            if(string.IsNullOrWhiteSpace(message)) throw new Exception("Write a description of your changes first.");
            log("Staging changes…");
            Git("add","-A","--",".");
            var staged=Git("-c","core.quotePath=false","diff","--cached","--name-only","--no-renames","-z").Split('\0',StringSplitOptions.RemoveEmptyEntries);
            if(staged.Except(state.Files.Select(x=>x[3..])).Any()) throw new Exception("Additional files appeared during staging. Review the list before pushing.");
            if(Git("diff","--cached","--name-only")!="") {
                Git("commit","-m",message.Trim());
                log("Committed "+Git("rev-parse","--short","HEAD")+".");
            }
        }
        if(Git("symbolic-ref","--short","HEAD")!=state.Branch||Git("remote","get-url","--push","--all",state.Alias)!=state.Remote) throw new Exception("Branch or remote changed. Push stopped.");
        log("Pushing to "+state.Alias+"/"+state.Branch+"…");
        Git("push","--set-upstream",state.Alias,"HEAD:refs/heads/"+state.Branch);
        log("Push complete. Updated "+state.Alias+"/"+state.Branch+".");
    }
}


