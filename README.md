# N8 Addon Sync

Download [N8-Addon-Sync.exe](https://github.com/kingnate04/N8-Addon-Sync/releases/latest/download/N8-Addon-Sync.exe) for Windows x64. Install [Git for Windows](https://git-scm.com/download/win) and sign in to your Git provider for private repositories.

Run the EXE. It installs a copy under your Windows user profile and checks for updates at launch. Close and reopen it to pick up a new release. Offline launches use the installed version.

Choose a repository and select a branch from the Branch menu. Confirm the switch before editing. Use the refresh arrow to find new remote branches. Commit or stash edits before switching. Pull and Push use only the selected branch. Refresh after saving your files, enter a description and review the files before pushing. Merge all to main combines all pushed branches in the selected repository after confirmation.

## Publishing

Push changes to main. GitHub Actions runs the Git tests, builds the self-contained EXE and publishes a numbered release. Check the Actions tab for failures. Keep the release asset name and version format intact. Only grant repository write access to trusted maintainers because releases run on users' computers.
