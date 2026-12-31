# N8 Addon Sync

Download [N8-Addon-Sync.exe](https://github.com/kingnate04/N8-Addon-Sync/releases/latest/download/N8-Addon-Sync.exe) for Windows x64. Install [Git for Windows](https://git-scm.com/download/win) and sign in to your Git provider for private repositories.

Run the EXE. It installs a copy under your Windows user profile and checks for updates at launch. Close and reopen it to pick up a new release. Offline launches use the installed version.

Use **Check for updates** to check manually. Confirm the restart to install an available release.

Select **Download Mod**, paste a GitHub repository link and click **Find branches**. Sign in through Git for Windows for private repositories. Choose a branch and click **Download Mod** to clone into Documents/My Games/ArmaReforgerWorkbench/addons. If the folder already exists, use Browse instead.

**Create branch** publishes a new branch from the current local commit and switches to it. You need write access. Uncommitted files stay local. Switching between branches at the same commit also preserves local edits.

**Stash** saves tracked and untracked edits locally, including resourceDatabase.rdb if listed. Switch branches, review the queued files and enter a description. The next Push restores them on the selected branch and commits them with any other local changes. Only one N8 stash is queued per repository. Other Git stashes stay separate.

**Restore stash** puts the queued files back in the current working folder for editing. Once restored, they appear under Changes and the next Push uses their latest contents. If a file overlaps local edits, N8 keeps the stash and stops.

**Delete stash** permanently removes the queued edits after confirmation. It leaves working files, unrelated Git stashes and Pull recovery copies in place.

**Settings** saves the database preference in the selected clone's local Git config. By default the app follows the repository's ignore rule. Checking Ignore resourceDatabase.rdb excludes it from new N8 stashes and commits. Unchecking permits an explicit add even when the file matches .gitignore. Existing remote commits and tracked files still follow Git's normal pull rules.

**Check branches** fetches every remote branch. Missing locally counts commits on that branch absent from your current checkout. Outside main counts commits absent from remote main. Updated flags a new or changed branch tip since the last fetch. Fetching leaves your files, branch and stash alone.

While the app is open it checks the selected repository every minute. New branches and pushes appear in the activity log and a desktop popup with a shortcut to Check branches. Changes between checks can be grouped together. The app refreshes the branch menu without pulling or merging. Turn off notifications and automatic checks for the selected clone in Settings.

Choose a repository and select a branch from the Branch menu. Confirm the switch before editing. Use the refresh arrow to find new remote branches. Commit or stash edits before switching between different commits.

**Pull** updates the current branch from its remote counterpart and remote main when available. It temporarily saves uncommitted work, including untracked files, then restores it for further editing. If changes conflict, review the files listed in the activity log. **Push** uses the latest working files and publishes only the selected branch. Refresh after saving your files, enter a description and review the files before pushing. Merge all to main combines all pushed branches in the selected repository after confirmation.

For a file conflict, choose **Keep mine** or **Use main** (or the named incoming branch). Each choice keeps one whole file. **Keep all mine** and **Use all from main** apply to remaining conflicts with the same source during this pull. Cancel pull to keep the original checkout. N8 retains a separate Git recovery stash when resolving conflicts involving uncommitted edits. It is separate from the next Push. Folder and rename conflicts can require manual review.

## Publishing

Push changes to main. GitHub Actions runs the Git tests, builds the self-contained EXE and publishes a numbered release. Check the Actions tab for failures. Keep the release asset name and version format intact. Only grant repository write access to trusted maintainers because releases run on users' computers.
