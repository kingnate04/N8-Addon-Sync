using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

record QueuedStash(string Reference, string Hash, string[] Files);
record BranchReport(string Name, string Commit, int Missing, int? OutsideMain, bool Updated);
record BranchNotice(string Name, string Commit, bool NewBranch, string Subject);
record PullConflict(string File, string Source, bool LocalDeleted, bool IncomingDeleted, int Remaining);
enum ConflictChoice { Cancel, KeepMine, UseIncoming, KeepAllMine, UseAllIncoming }
record State(string Branch, string Head, string[] Files, string Target, string Remote, string Alias, string Pending)
{
    public QueuedStash? Stash { get; init; }
    public bool IgnoreDatabase { get; init; }
    public bool NotifyBranches { get; init; } = true;
}
class Repo(string root, Action<string> log)
{
    public readonly string Dir=root;
    string? temporaryIndex;
    string Run(bool allowFailure, string[] args, string? input = null)
    {
        var si=new ProcessStartInfo("git.exe") { WorkingDirectory=Dir, UseShellExecute=false,
            CreateNoWindow=true, RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 };
        si.Environment["GIT_TERMINAL_PROMPT"]="0";
        if (input != null)
        {
            si.RedirectStandardInput = true;
            si.StandardInputEncoding = new UTF8Encoding(false);
        }
        if (temporaryIndex != null)
        {
            si.Environment["GIT_INDEX_FILE"] = temporaryIndex;
            si.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        }
        if (args[0] == "ls-remote" && args[1] == "--heads") si.Environment["GCM_INTERACTIVE"]="never";
        si.Environment["GIT_MERGE_AUTOEDIT"]="no";
        foreach(var a in args) si.ArgumentList.Add(a);
        using var p=Process.Start(si)!;
        var stdout=p.StandardOutput.ReadToEndAsync();
        var stderr=p.StandardError.ReadToEndAsync();
        if (input != null)
        {
            p.StandardInput.Write(input);
            p.StandardInput.Close();
        }
        if (args[0] == "ls-remote" && !p.WaitForExit(15000))
        {
            p.Kill(entireProcessTree: true);
            throw new TimeoutException("The remote branch check timed out.");
        }
        p.WaitForExit();
        var output=stdout.Result.TrimEnd('\r','\n');
        var err=stderr.Result.Trim();
        if(p.ExitCode==0 || (p.ExitCode==1 && args[0]=="merge-tree" && args.Contains("--name-only"))) return output;
        if(allowFailure) return "";
        var msg=args[0]=="merge-tree" && output.Length>0 ? output : err.Length>0?err:output;
        throw new Exception(Regex.Replace(msg.Length>0?msg:"Git could not complete "+args[0],@"https?://[^/\s]+@", "https://"));
    }
    string Git(params string[] a)=>Run(false,a);
    string Try(params string[] a)=>Run(true,a);
    string Ref(string name)=>Try("rev-parse","--verify","--quiet",name);
    public bool IsRoot()=>Try("rev-parse","--is-inside-work-tree")=="true";
    public static string GitHubUrl(string input)
    {
        var match = Regex.Match(input.Trim(),
            @"\Ahttps://github\.com/([a-zA-Z0-9-]+)/([a-zA-Z0-9_.-]+)(?:/tree/[^?#]*)?/?(?:[?#].*)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) throw new Exception("Paste a GitHub repository link such as https://github.com/owner/mod.");
        var name = match.Groups[2].Value;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0 || name.EndsWith('.') || name.Length > 100 ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|$)", RegexOptions.IgnoreCase))
            throw new Exception("This repository name cannot be used as a Windows folder.");
        return $"https://github.com/{match.Groups[1].Value}/{name}.git";
    }
    public static string DestinationFor(string addons, string url) =>
        Path.Combine(addons, Path.GetFileNameWithoutExtension(url));

    public string[] RemoteBranches(string url)
    {
        Directory.CreateDirectory(Dir);
        var lines = Git("ls-remote", "--symref", "--", url, "HEAD", "refs/heads/*")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        const string prefix = "refs/heads/";
        var head = lines.FirstOrDefault(line => line.StartsWith("ref: " + prefix, StringComparison.Ordinal));
        var defaultName = head?.Split('\t')[0][(5 + prefix.Length)..];
        var names = lines.Select(line => line.Split('\t').Last())
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => name[prefix.Length..])
            .OrderByDescending(name => name == defaultName)
            .ThenBy(name => name, StringComparer.Ordinal).ToArray();
        if (names.Length == 0) throw new Exception("This repository has no branches to download.");
        return names;
    }

    public string CloneAddon(string url, string branch)
    {
        var destination = DestinationFor(Dir, url);
        if (Path.Exists(destination)) throw new Exception("That folder already exists. Use Browse to open it.\n" + destination);
        Directory.CreateDirectory(Dir);
        var staging = Path.Combine(Dir, ".n8-download-" + Guid.NewGuid().ToString("N"));
        try
        {
            Git("clone", "--branch", branch, "--", url, staging);
            var cloned = new Repo(staging, log).Inspect();
            if (cloned.Branch != branch || cloned.Remote != url)
                throw new Exception("Git returned a different branch or repository. Check the link and try again.");
            Directory.Move(staging, destination);
            return destination;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
    const string Database = "resourceDatabase.rdb";
    const string DatabaseSetting = "n8.ignoreResourceDatabase";
    public void SetIgnoreDatabase(bool ignore)
    {
        Git("config", "--local", DatabaseSetting, ignore ? "true" : "false");
    }
    public void SetBranchNotifications(bool enabled)
    {
        Git("config", "--local", "n8.notifyBranches", enabled ? "true" : "false");
    }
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
        var setting = Try("config", "--local", "--bool", "--get", DatabaseSetting);
        var ignore = setting == "true" || (setting == "" && Try("check-ignore", "--no-index", "--", Database) != "");
        if (ignore)
            files = files.Where(file => !file[3..].Equals(Database, StringComparison.OrdinalIgnoreCase)).ToArray();
        else if (File.Exists(Path.Combine(Dir, Database)) && !files.Any(file => file[3..].Equals(Database, StringComparison.OrdinalIgnoreCase))
            && Ref("HEAD:" + Database) == "" && Try("ls-files", "--", Database) == "")
            files = files.Append("?? " + Database).ToArray();
        var upstream="refs/remotes/"+alias+"/"+branch;
        var pending=Ref(upstream)==""?"New remote branch":Git("rev-list","--count",upstream+"..HEAD")+" local commits ahead";
        return new(branch,Git("rev-parse","HEAD"),files,target,remote,alias,pending)
        {
            Stash = PendingStash(), IgnoreDatabase = ignore,
            NotifyBranches = Try("config", "--local", "--bool", "--get", "n8.notifyBranches") != "false"
        };
    }
    const string StashLabel = "N8 Addon Sync next push ";
    QueuedStash? PendingStash()
    {
        var entry = Git("stash", "list", "--format=%gd%x09%H%x09%gs")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 3))
            .FirstOrDefault(parts => parts.Length == 3 && parts[2].Contains(": " + StashLabel, StringComparison.Ordinal));
        if (entry == null) return null;
        var files = Git("-c", "core.quotePath=false", "stash", "show", "--include-untracked",
            "--name-only", "--no-renames", "-z", entry[1]).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return new(entry[0], entry[1], files);
    }
    public void Stash(State state)
    {
        Check(state);
        if (state.Stash != null) throw new Exception("A stash is already queued. Push it before stashing again.");
        if (state.Files.Length == 0) throw new Exception("There are no changes to stash.");
        SaveLocalFiles(state, StashLabel + Guid.NewGuid().ToString("N"));
        var after = Inspect();
        if (after.Stash == null || after.Files.Length != 0)
            throw new Exception("Check the remaining changes before switching branches.");
        log("Saved the changes locally. Your next Push will include the stash on the selected branch.");
    }
    public void DeleteStash(State state)
    {
        var current = Check(state);
        var queued = current.Stash ?? throw new Exception("No N8 stash is queued for the next push.");
        // Another Git client may have added its own stash since the dialog opened.
        if (Ref(queued.Reference) != queued.Hash)
            throw new Exception("The stash list changed. Refresh before deleting.");
        Git("stash", "drop", queued.Reference);
        log($"Deleted the queued stash ({queued.Files.Length} {(queued.Files.Length == 1 ? "file" : "files")}).");
    }
    public State RestoreStash(State state)
    {
        var current = Check(state);
        var stash = current.Stash ?? throw new Exception("No N8 stash is queued for the next push.");
        var overlap = current.Files.Select(file => file[3..])
            .Intersect(stash.Files, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (overlap != null)
            throw new Exception("A file has both local and stashed changes. Review it before restoring.\n" + overlap);

        // Preview the stash against the destination before Git touches the working tree.
        var untracked = Ref(stash.Hash + "^3");
        if (untracked != "")
        {
            var paths = Git("ls-tree", "-r", "--name-only", "-z", untracked)
                .Split('\0', StringSplitOptions.RemoveEmptyEntries);
            var existing = paths.FirstOrDefault(path => Path.Exists(Path.Combine(Dir, path)));
            if (existing != null)
                throw new Exception("The stashed file already exists in this folder. Review it before restoring.\n" + existing);
        }
        var snapshot = LocalSnapshot(stash.Hash, Ref(stash.Hash + "^1"));
        MergeTree(current.Head, snapshot, "stash", null, out _);
        current = Check(state);
        var reference = current.Stash!.Reference;
        if (Ref(reference) != stash.Hash) throw new Exception("The stash list changed. Refresh before restoring.");
        log("Restoring the queued stash on " + current.Branch + "…");
        try { Git("stash", "apply", stash.Hash); }
        catch (Exception ex) { throw new Exception("Git kept the stash. Review the working folder before retrying.\n" + ex.Message); }
        var restored = Inspect();
        var allowed = current.Files.Select(file => file[3..]).Concat(stash.Files);
        if (restored.Branch != state.Branch || restored.Head != state.Head || restored.Remote != state.Remote ||
            restored.Stash?.Hash != stash.Hash || restored.Files.Select(file => file[3..]).Except(allowed).Any() ||
            Ref(restored.Stash.Reference) != stash.Hash)
            throw new Exception("Review the restored files. The stash is still saved.");
        Git("stash", "drop", restored.Stash.Reference);
        log("Stash restored. Edit the files and push when ready.");
        return Inspect();
    }
    void SaveLocalFiles(State state, string label)
    {
        if (state.IgnoreDatabase && Try("check-ignore", "--", Database) == "")
            Git("stash", "push", "--include-untracked", "-m", label, "--", ".", ":(exclude,top,icase)" + Database);
        else
        {
            IncludeIgnoredDatabase(state);
            Git("stash", "push", "--include-untracked", "-m", label);
        }
    }
    State Check(State expected,bool compareFiles=true)
    {
        var now=Inspect();
        if(expected.Branch!=now.Branch || expected.Head!=now.Head || expected.Remote!=now.Remote || expected.Alias!=now.Alias ||
           now.IgnoreDatabase != expected.IgnoreDatabase || now.Stash?.Hash != expected.Stash?.Hash || (compareFiles&&!now.Files.SequenceEqual(expected.Files)))
            throw new Exception("The branch or files changed. Review the updated list and try again.");
        return now;
    }
    Dictionary<string,string> RemoteTips(string alias)
    {
        string prefix = "refs/remotes/" + alias + "/";
        return Git("for-each-ref", "--format=%(refname)%09%(objectname)", prefix)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts[0] != prefix + "HEAD")
            .ToDictionary(parts => parts[0][prefix.Length..], parts => parts[1]);
    }
    void FetchBranches(State state)
    {
        string prefix = "refs/remotes/" + state.Alias + "/";
        Git("fetch", "--prune", "--no-tags", state.Alias, "+refs/heads/*:" + prefix + "*");
    }
    public BranchNotice[] PollBranches(State state)
    {
        if (!state.NotifyBranches) return Array.Empty<BranchNotice>();
        var before = RemoteTips(state.Alias);
        const string prefix = "refs/heads/";
        var heads = Git("ls-remote", "--heads", "--", state.Alias)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .ToDictionary(parts => parts[1][prefix.Length..], parts => parts[0]);
        if (heads.Count == before.Count && heads.All(pair => before.TryGetValue(pair.Key, out var old) && old == pair.Value))
            return Array.Empty<BranchNotice>();
        FetchBranches(state);
        var after = RemoteTips(state.Alias);
        if (before.Count == 0) return Array.Empty<BranchNotice>();
        return after.Where(pair => !before.TryGetValue(pair.Key, out var old) || old != pair.Value)
            .Where(pair => Ref("refs/heads/" + pair.Key) != pair.Value)
            .Select(pair => new BranchNotice(pair.Key, pair.Value, !before.ContainsKey(pair.Key),
                Git("log", "-1", "--no-show-signature", "--format=%s", pair.Value))).ToArray();
    }
    public BranchReport[] CheckBranches(State state)
    {
        Check(state);
        var before = RemoteTips(state.Alias);
        FetchBranches(state);
        var remote = RemoteTips(state.Alias);
        if (remote.Count == 0) throw new Exception("The remote has no branches.");
        remote.TryGetValue("main", out var main);
        int Missing(string basis, string tip) => basis == tip ? 0 :
            int.Parse(Git("rev-list", "--count", basis + ".." + tip));
        var reports = remote.Select(pair =>
        {
            int missing = Missing(state.Head, pair.Value);
            int? outside = main == null ? null : main == state.Head ? missing : Missing(main, pair.Value);
            bool updated = !before.TryGetValue(pair.Key, out var previous) || previous != pair.Value;
            return new BranchReport(pair.Key, pair.Value, missing, outside, updated);
        }).OrderByDescending(row => row.Name == state.Branch).ThenBy(row => row.Name, StringComparer.Ordinal).ToArray();
        Check(state);
        return reports;
    }
    public string[] Branches(State state, bool refresh)
    {
        if (refresh)
        {
            try { FetchBranches(state); }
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
    void EnsureTracking(string alias, string branch)
    {
        // A single-branch clone can fetch other tips explicitly, but Git needs a
        // configured mapping before it can use one as an upstream during checkout.
        string key = "remote." + alias + ".fetch";
        string prefix = "refs/heads/";
        string destination = "refs/remotes/" + alias + "/";
        var mappings = Try("config", "--get-all", key).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.TrimStart('+'));
        var specific = prefix + branch + ":" + destination + branch;
        if (!mappings.Contains(prefix + "*:" + destination + "*") && !mappings.Contains(specific))
            Git("config", "--local", "--add", key, "+" + specific);
    }
    public void CreateBranch(State state, string branch)
    {
        // Only the confirmed commit is published. New working files can arrive while the dialog is open.
        Check(state, compareFiles: false);
        if (branch.StartsWith('-') || branch.StartsWith("N8-backup/", StringComparison.OrdinalIgnoreCase) ||
            Try("check-ref-format", "--branch", branch) != branch || branch.Length == 0)
            throw new Exception("Choose a valid Git branch name, such as hydra or props/doors.");
        if (Branches(state, false).Contains(branch, StringComparer.OrdinalIgnoreCase))
            throw new Exception("That branch already exists. Select it in the Branch menu.");
        EnsureTracking(state.Alias, branch);
        var target = "refs/heads/" + branch;
        log("Creating " + branch + " on " + state.Alias + "…");
        // An empty lease requires the remote branch to be absent, even if another user creates it concurrently.
        var result = Git("push", "--porcelain", "--force-with-lease=" + target + ":",
            state.Alias, state.Head + ":" + target);
        if (!result.Split('\n').Any(line => line.StartsWith("*\t", StringComparison.Ordinal)))
            throw new Exception("That branch already exists. Refresh and select it.");
        log("Created " + branch + " on the remote.");
        Git("fetch", "--no-tags", state.Alias, target + ":refs/remotes/" + state.Alias + "/" + branch);
        Check(state, compareFiles: false);
        var tracking = "refs/remotes/" + state.Alias + "/" + branch;
        if (Ref(tracking) != state.Head)
            throw new Exception("The new remote branch changed. Refresh and review it before switching.");
        Git("switch", "--no-overwrite-ignore", "--track", "-c", branch, tracking);
        log("Switched to " + branch + ".");
    }
    public void SwitchBranch(State state, string branch)
    {
        var current = Check(state, compareFiles: false);
        if (!Branches(state, false).Contains(branch) || branch.StartsWith('-'))
            throw new Exception("Branch unavailable. Refresh the branch list.");
        var local = Ref("refs/heads/" + branch);
        var target = local != "" ? local : Ref("refs/remotes/" + state.Alias + "/" + branch);
        if (target == "") throw new Exception("Branch unavailable. Refresh the branch list.");
        if (current.Files.Length != 0 && target != state.Head)
        {
            // A failed Git switch may already have written the destination tree
            // to the index and working folder. Only finish an exact match.
            bool matches = current.Files.All(file => file[1] == ' ' && file[0] != '?') &&
                Git("diff", "--no-ext-diff", "--cached", "--name-only", target, "--") == "" &&
                Git("diff", "--no-ext-diff", "--name-only", "--") == "";
            if (!matches)
                throw new Exception("This branch has different commits. Push or stash your edits before switching.");
            log("Staged files match " + branch + ". Finishing the switch.");
        }
        if (local != "")
        {
            var remote = Try("config", "--get", "branch." + branch + ".remote");
            if (remote != "" && remote != state.Alias)
                throw new Exception("This local branch tracks a different remote. Check its Git settings.");
            Git("switch", "--no-guess", "--no-overwrite-ignore", "--", branch);
        }
        else
        {
            EnsureTracking(state.Alias, branch);
            Git("switch", "--no-overwrite-ignore", "--track", "-c", branch,
                "refs/remotes/" + state.Alias + "/" + branch);
        }
        log("Switched to " + branch + ".");
    }
    public void Pull(State state, Func<PullConflict,ConflictChoice>? choose = null)
    {
        var choices = new Dictionary<string,ConflictChoice>();
        ConflictChoice Resolve(PullConflict conflict)
        {
            if (choices.TryGetValue(conflict.Source, out var savedChoice)) return savedChoice;
            var choice = choose!(conflict);
            if (choice is ConflictChoice.KeepAllMine or ConflictChoice.UseAllIncoming)
                choices[conflict.Source] = choice;
            return choice;
        }
        Func<PullConflict,ConflictChoice>? resolver = choose == null ? null : Resolve;
        Check(state);
        log("Checking " + state.Alias + "…");
        FetchBranches(state);
        Check(state);
        var tips = RemoteTips(state.Alias);
        var result = state.Head;
        var latestSource = state.Branch;
        foreach (var branch in new[] { state.Branch, "main" }.Distinct())
        {
            if (!tips.TryGetValue(branch, out var incoming))
            {
                if (branch == state.Branch)
                    throw new Exception("No remote branch named " + branch + ". Push to publish it.");
                log("No remote main branch found. Using " + state.Branch + " only.");
                continue;
            }
            if (Git("rev-list", "--count", result + ".." + incoming) == "0") continue;
            latestSource = branch;
            var source = state.Alias + "/" + branch;
            log("Checking " + source + " for conflicts…");
            if (Git("rev-list", "--count", incoming + ".." + result) == "0")
            {
                result = incoming;
                continue;
            }
            var tree = MergeTree(result, incoming, branch, resolver, out _);
            result = Git("commit-tree", tree, "-p", result, "-p", incoming,
                "-m", $"N8 Merge {source} into {state.Branch}");
        }
        if (result == state.Head)
        {
            log("Already up to date on " + state.Branch + ".");
            return;
        }

        Check(state);
        var backup = "N8-backup/" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..5];
        Git("branch", backup, state.Head);
        string? saved = null;
        if (state.Files.Length != 0)
        {
            log("Temporarily saving local changes…");
            var previous = Ref("refs/stash");
            SaveLocalFiles(state, "N8 Pull " + backup);
            saved = Ref("refs/stash");
            if (saved == "" || saved == previous) throw new Exception("Git could not save your edits. Pull stopped.");
        }
        string? resolvedTree = null;
        try
        {
            if (saved != null)
            {
                var local = LocalSnapshot(saved, state.Head);
                var merged = MergeTree(result, local, latestSource, resolver, out var conflicts, localEdit: true);
                if (conflicts) resolvedTree = merged;
            }
            var current = Inspect();
            if (current.Head != state.Head || current.Branch != state.Branch || current.Files.Length != 0)
                throw new Exception("The working folder changed during Pull.");
            Git("merge", "--ff-only", "--no-overwrite-ignore", result);
        }
        catch
        {
            if (saved != null && Ref("HEAD") == state.Head && Git("symbolic-ref", "--short", "HEAD") == state.Branch)
                RestorePullFiles(saved, true);
            throw;
        }
        if (saved != null)
        {
            if (resolvedTree == null) RestorePullFiles(saved, false);
            else
            {
                // Apply only the resolved working files. Keep the original stash for recovery,
                // separate from any stash explicitly queued for the next push.
                var paths = Git("diff", "--name-only", "--no-renames", "-z", result, resolvedTree)
                    .Split('\0', StringSplitOptions.RemoveEmptyEntries);
                if (paths.Length > 0)
                    Git(new[]{"--literal-pathspecs","restore","--worktree","--source=" + resolvedTree,"--"}
                        .Concat(paths).ToArray());
                log("Original edits saved in Git stash " + saved[..8] + " for recovery.");
            }
            log("Local edits restored. Keep editing them and Push when ready.");
        }
        log("Pull complete on " + state.Branch + ". Backup: " + backup);
    }

    string LocalSnapshot(string saved, string head)
    {
        var untracked = Ref(saved + "^3");
        if (untracked == "") return saved;
        // Build a complete local tree without adding untracked files to the real index.
        var directory = Directory.CreateTempSubdirectory("n8-index-");
        try
        {
            var scratch = new Repo(Dir, log) { temporaryIndex = Path.Combine(directory.FullName, "index") };
            scratch.Git("read-tree", "--empty");
            var empty = scratch.Git("write-tree");
            scratch.Git("read-tree", "-m", empty, saved, untracked);
            return Git("commit-tree", scratch.Git("write-tree"), "-p", head, "-m", "N8 local work preview");
        }
        finally { directory.Delete(true); }
    }

    string MergeTree(string first, string second, string source, Func<PullConflict,ConflictChoice>? choose,
        out bool conflicts, bool localEdit = false)
    {
        var entries = Git("merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", first, second)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0 || !Regex.IsMatch(entries[0], "^[a-f0-9]{40,64}$"))
            throw new Exception("Git could not preview the merge.");
        conflicts = entries.Length > 1;
        if (!conflicts) return entries[0];
        if (choose == null) throw new Exception("Merge needs review. " + string.Join("\n", entries.Skip(1)));
        var mine = localEdit ? second : first;
        var incoming = localEdit ? first : second;
        var directory = Directory.CreateTempSubdirectory("n8-index-");
        try
        {
            var scratch = new Repo(Dir, log) { temporaryIndex = Path.Combine(directory.FullName, "index") };
            scratch.Git("read-tree", entries[0]);
            var files = entries.Skip(1).Distinct().ToArray();
            var conflictsByName = new HashSet<string>(files, StringComparer.Ordinal);
            Dictionary<string,string> Entries(string commit)
            {
                return scratch.Git("ls-tree", "-r", "-t", "-z", commit)
                    .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                    .Select(row => row.Split('\t', 2))
                    .Where(row => conflictsByName.Contains(row[1]))
                    .ToDictionary(row => row[1], row => row[0]);
            }
            var mineEntries = Entries(mine);
            var incomingEntries = Entries(incoming);
            var updates = new StringBuilder();
            var previous = ConflictChoice.Cancel;
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                mineEntries.TryGetValue(file, out var local);
                incomingEntries.TryGetValue(file, out var remote);
                if ((local == null && remote == null) || local?.StartsWith("040000 ") == true || remote?.StartsWith("040000 ") == true)
                    throw new Exception("This folder or rename conflict needs manual review. " + file);
                var choice = choose(new PullConflict(file, source, local == null, remote == null, files.Length - i));
                if (choice == ConflictChoice.Cancel) throw new OperationCanceledException("Pull cancelled. Your edits are unchanged.");
                var keep = choice is ConflictChoice.KeepMine or ConflictChoice.KeepAllMine;
                var chosen = keep ? local : remote;
                updates.Append(chosen ?? "0 " + new string('0', entries[0].Length)).Append('\t').Append(file).Append('\0');
                if (choice is ConflictChoice.KeepMine or ConflictChoice.UseIncoming)
                    log(file + " • " + (keep ? "Kept mine" : "Used " + source));
                else if (i == 0 || choice != previous)
                    log((keep ? "Kept mine" : "Used " + source) + " for " + (files.Length - i) + " conflicts.");
                previous = choice;
            }
            scratch.Run(false, new[]{"update-index", "-z", "--index-info"}, updates.ToString());
            return scratch.Git("write-tree");
        }
        finally { directory.Delete(true); }
    }
    void RestorePullFiles(string saved, bool original)
    {
        try
        {
            if (original) Git("stash", "apply", "--index", saved);
            else Git("stash", "apply", saved);
            // The live files now hold the edits. Never queue a stale copy for a future push.
            if (Ref("refs/stash") == saved) Git("stash", "drop", "stash@{0}");
        }
        catch (Exception ex)
        {
            throw new Exception("Git kept the local backup " + saved + ". Review the working folder before pushing.\n" + ex.Message);
        }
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
    void IncludeIgnoredDatabase(State state)
    {
        if (state.Files.Contains("?? " + Database) && Try("check-ignore", "--", Database) != "")
            Git("add", "-f", "--", Database);
    }
    public bool NeedsIdentity() =>
        Try("-c", "user.useConfigOnly=true", "var", "GIT_AUTHOR_IDENT") == "" ||
        Try("-c", "user.useConfigOnly=true", "var", "GIT_COMMITTER_IDENT") == "";

    public void SaveIdentity(string name, string email)
    {
        name = name.Trim();
        email = email.Trim();
        if (name.Length == 0 || Regex.IsMatch(name, @"[<>\p{Cc}]") ||
            !Regex.IsMatch(email, @"^[^\s<>@]+@[^\s<>@]+\.[^\s<>@]+$"))
            throw new Exception("Enter your name and a valid GitHub email address.");
        Git("config", "--local", "user.name", name);
        Git("config", "--local", "user.email", email);
        if (NeedsIdentity()) throw new Exception("Git could not use this identity. Check your Git configuration.");
    }
    public void Push(State state,string message)
    {
        var current = Check(state);
        if (state.IgnoreDatabase && Git("diff", "--cached", "--name-only", "--", Database) != "")
            throw new Exception("The database is already staged. Unstage it or turn off Ignore in Settings before pushing.");
        if ((state.Files.Length != 0 || state.Stash != null) && string.IsNullOrWhiteSpace(message))
            throw new Exception("Write a description of your changes first.");
        if (current.Stash is { } stash)
        {
            if (state.IgnoreDatabase && stash.Files.Contains(Database, StringComparer.OrdinalIgnoreCase))
                throw new Exception("Your queued stash contains the database. Turn off Ignore in Settings to include it.");
            state = RestoreStash(current);
        }
        if(state.Files.Length>0) {
            log("Staging changes…");
            if (state.IgnoreDatabase && Try("check-ignore", "--", Database) == "")
                Git("add", "-A", "--", ".", ":(exclude,top,icase)" + Database);
            else
            {
                Git("add","-A","--",".");
                if (!state.IgnoreDatabase) IncludeIgnoredDatabase(state);
            }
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


