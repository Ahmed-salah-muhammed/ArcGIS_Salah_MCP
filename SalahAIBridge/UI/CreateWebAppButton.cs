using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_CreateAppBtn — the <b>Deploy Web App</b> button (the class name is historical; Config.daml is
    /// the source of truth for which class backs which caption). It pushes a generated web app folder to a
    /// GitHub repository and can switch GitHub Pages on, with the SAME pipeline the MCP tool
    /// <c>webapp_github_pipeline</c> uses (arcgis_pro_salah_mcp.webapp.github; the token goes in on stdin,
    /// never on the command line).
    ///
    /// The repository it creates is PUBLIC, so this button is careful about what it pushes: the folder
    /// offered is the one Create Web App / Create Dashboard just wrote (it used to be a fixed
    /// "webapp-build" even after a dashboard was generated elsewhere); the folder must look like a
    /// generated app (index.html and config.js); and the user confirms the file count, the size and the
    /// word "public" before anything is sent. A folder typed one level too high used to upload the whole
    /// project, .aprx and geodatabase included.
    /// </summary>
    internal class CreateWebAppButton : ArcGIS.Desktop.Framework.Contracts.Button
    {
        private const string Title = "Salah MCP — Deploy Web App";
        private static bool _busy;

        private sealed class Input
        {
            public string RepoName, Token, AppDir, DeployMode;
        }

        protected override async void OnClick()
        {
            if (_busy)
            {
                Ui.Info("A deployment is already running. Wait for it to finish, or cancel it in its window.", Title);
                return;
            }
            try
            {
                string defaultDir = Session.LastOutputDir ?? Environment.GetEnvironmentVariable("ARCGIS_WEBAPP_OUT");
                if (string.IsNullOrWhiteSpace(defaultDir))
                {
                    string home = await QueuedTask.Run(() => Project.Current?.HomeFolderPath);
                    defaultDir = Path.Combine(
                        !string.IsNullOrEmpty(home) ? home : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "webapp-build");
                }

                var input = ShowWizard(defaultDir);
                if (input == null) return;

                // A repository of that name that already exists is never written to without asking: the first run
                // answers repo_exists with what would be replaced, and only a "yes" runs it again with overwrite.
                ProPython.Result res;
                bool overwrite = false, hidden;
                while (true)
                {
                    using var cts = new CancellationTokenSource();
                    var progress = new ProgressWindow(Title, "Creating the repository and pushing the files…", cts.Cancel);
                    _busy = true;
                    try
                    {
                        res = await ProPython.RunModuleAsync("arcgis_pro_salah_mcp.webapp.github", new
                        {
                            repo_name = input.RepoName,
                            token = input.Token,
                            deploy_mode = input.DeployMode,
                            app_dir = input.AppDir,
                            overwrite,
                        }, progress.Report, cts.Token);
                    }
                    finally
                    {
                        _busy = false;
                        progress.Close();
                    }
                    hidden = progress.WasHidden;
                    if (!overwrite && !res.Cancelled && !res.Ok && Str(res.Data, "code") == "repo_exists")
                    {
                        if (!Ui.Confirm(ExistingRepoQuestion(input, res.Data), Title))
                            return;
                        overwrite = true;
                        continue;
                    }
                    break;
                }

                if (res.Cancelled)
                {
                    Ui.Info("The deployment was cancelled. Files that were already pushed stay in the repository.", Title);
                    return;
                }
                if (!res.Ok)
                {
                    string repoUrl = res.Data.ValueKind == JsonValueKind.Object &&
                                     res.Data.TryGetProperty("repository_url", out var ru) && ru.ValueKind == JsonValueKind.String
                        ? "\n\nRepository: " + ru.GetString() : "";
                    Ui.Error("The web app was not deployed.",
                        (res.Details == null ? res.Error : res.Error + "\n\n" + res.Details) + repoUrl, Title);
                    return;
                }

                ShowResult(input, res.Data, hidden);
            }
            catch (Exception ex)
            {
                Ui.Error("The deployment failed.", ex.Message, Title);
            }
        }

        private static string Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() : null;

        /// <summary>The question for a repository that already exists, from the repo_exists answer.</summary>
        private static string ExistingRepoQuestion(Input input, JsonElement data)
        {
            bool ours = data.TryGetProperty("made_by_salah_mcp", out var m) && m.ValueKind == JsonValueKind.True;
            var replaced = data.TryGetProperty("files_replaced", out var f) && f.ValueKind == JsonValueKind.Array
                ? f.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToList()
                : new List<string>();
            string branch = Str(data, "default_branch") ?? "main";
            string files = replaced.Count == 0
                ? "None of its files has the name of a file of this app, so nothing in it is replaced."
                : $"These {replaced.Count} of its files are replaced: " + string.Join(", ", replaced.Take(8)) +
                  (replaced.Count > 8 ? ", …" : "") + ".";
            return $"You already have a repository named \"{input.RepoName}\"" +
                   (ours ? " (an earlier deployment from Salah MCP)." : ", and Salah MCP did not create it.") +
                   "\n\n" + files + " Its other files stay as they are." +
                   (input.DeployMode == "live" ? $"\nGitHub Pages is switched on for its {branch} branch." : "") +
                   "\n\nDeploy into this repository?";
        }

        // ---------------------------------------------------------------------
        //  The wizard
        // ---------------------------------------------------------------------
        private static Input ShowWizard(string defaultDir)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Label(
                "Push a generated web app to a GitHub repository. The repository is public: anyone can see its files.",
                12, muted: true, margin: new Thickness(0, 0, 0, 14)));

            panel.Children.Add(Ui.Label("Web app folder", margin: new Thickness(0, 0, 0, 4)));
            var (dirRow, dirBox) = Ui.FolderRow(defaultDir);
            panel.Children.Add(dirRow);
            var folderInfo = Ui.Label("", 11, muted: true, margin: new Thickness(0, 4, 0, 0));
            panel.Children.Add(folderInfo);

            panel.Children.Add(Ui.Label("Repository name", margin: new Thickness(0, 12, 0, 4)));
            var repoBox = Ui.Input(Session.Recall("deploy.repo", "my-arcgis-app"),
                "Letters, digits, hyphens, underscores and dots. If a repository of yours already has this name, you are " +
                "asked before anything in it is replaced.");
            panel.Children.Add(repoBox);

            panel.Children.Add(Ui.Label("GitHub personal access token", margin: new Thickness(0, 12, 0, 4)));
            var tokenBox = Ui.Secret();
            tokenBox.ToolTip = "Used for this deployment only; it is not stored.";
            panel.Children.Add(tokenBox);
            panel.Children.Add(Ui.Link("Create a token (classic, with the \"repo\" scope)",
                () => Ui.OpenUrl("https://github.com/settings/tokens/new?scopes=repo&description=Salah%20MCP%20deploy"),
                12, new Thickness(0, 5, 0, 0)));

            panel.Children.Add(Ui.Label("What to do", margin: new Thickness(0, 14, 0, 6)));
            bool live = Session.Recall("deploy.mode", "upload") == "live";
            var optUpload = Ui.Radio("Upload the files only", "mode", !live);
            var optLive = Ui.Radio("Upload and publish as a website (GitHub Pages)", "mode", live);
            var modes = new StackPanel();
            modes.Children.Add(optUpload);
            modes.Children.Add(optLive);
            panel.Children.Add(modes);

            var deploy = Ui.Primary("Deploy", 120);
            var cancel = Ui.Secondary("Cancel", 90, isCancel: true);
            panel.Children.Add(Ui.Buttons(deploy, cancel));

            var window = Ui.Dialog(Title, panel, 500);

            (int files, long bytes, string problem) Inspect(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    return (0, 0, "This folder does not exist. Generate the app first with Create Web App or Create Dashboard.");
                if (!File.Exists(Path.Combine(dir, "index.html")) || !File.Exists(Path.Combine(dir, "config.js")))
                    return (0, 0, "This is not a generated web app: it has no index.html and config.js. " +
                                  "Choose the folder Create Web App or Create Dashboard wrote.");
                int files = 0;
                long bytes = 0;
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (file.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar)) continue;
                    files++;
                    try { bytes += new FileInfo(file).Length; } catch { /* unreadable: counted as 0 */ }
                    if (files > 5000) break;
                }
                if (files > 200 || bytes > 25L * 1024 * 1024)
                    return (files, bytes, $"This folder holds {files:N0} files ({bytes / 1048576.0:N1} MB): far more than a " +
                                          "generated web app. It looks like the wrong folder, and everything in it would become public.");
                return (files, bytes, null);
            }

            void Refresh()
            {
                var (files, bytes, problem) = Inspect(dirBox.Text?.Trim().Trim('"'));
                folderInfo.Text = problem ?? $"{files} files, {Math.Max(bytes / 1024.0, 0.1):N0} KB will be pushed.";
                folderInfo.Foreground = problem == null ? Ui.Muted : Ui.Bad;
            }
            dirBox.TextChanged += (_, _) => Refresh();
            Refresh();

            Input result = null;
            deploy.Click += (_, _) =>
            {
                string dir = dirBox.Text?.Trim().Trim('"');
                var (files, bytes, problem) = Inspect(dir);
                if (problem != null)
                {
                    Ui.Warn(problem, Title);
                    dirBox.Focus();
                    return;
                }
                string typed = repoBox.Text?.Trim() ?? "";
                // GitHub itself replaces every other character with a hyphen; the pushes must use the same name
                string repo = Regex.Replace(typed, @"[^A-Za-z0-9._-]+", "-").Trim('-', '.');
                if (repo.Length == 0 || repo.Length > 100)
                {
                    Ui.Warn("Give the repository a name (letters, digits, hyphens, underscores and dots; 100 at most).", Title);
                    repoBox.Focus();
                    return;
                }
                string token = tokenBox.Password?.Trim();
                if (string.IsNullOrWhiteSpace(token))
                {
                    Ui.Warn("Paste a GitHub personal access token. The link under the box creates one.", Title);
                    tokenBox.Focus();
                    return;
                }
                bool pages = optLive.IsChecked == true;
                if (!Ui.Confirm(
                        $"{files} files ({Math.Max(bytes / 1024.0, 0.1):N0} KB) from\n{dir}\n\nwill be pushed to the PUBLIC " +
                        $"GitHub repository \"{repo}\"" + (repo != typed ? $" (GitHub's form of \"{typed}\")" : "") +
                        (pages ? " and published as a website" : "") +
                        ".\n\nAnyone on the internet can read a public repository. Continue?", Title))
                    return;

                result = new Input { RepoName = repo, Token = token, AppDir = dir, DeployMode = pages ? "live" : "upload" };
                Session.Remember("deploy.repo", repo);
                Session.Remember("deploy.mode", result.DeployMode);
                window.DialogResult = true;
            };

            window.ShowDialog();
            return result;
        }

        // ---------------------------------------------------------------------
        //  The result: links, and an honest account of anything that did not work
        // ---------------------------------------------------------------------
        private static void ShowResult(Input input, JsonElement data, bool wasHidden)
        {
            string Str(string name) =>
                data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            int Int(string name) =>
                data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

            string repoUrl = Str("repository_url"), liveUrl = Str("production_url"), pagesError = Str("pages_error");
            int pushed = Int("files_pushed"), total = Int("files_total");
            var errors = new List<string>();
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("push_errors", out var pe) &&
                pe.ValueKind == JsonValueKind.Array)
                errors = pe.EnumerateArray().Select(e => e.GetString()).Where(e => e != null).ToList();
            bool wantedPages = input.DeployMode == "live";

            var panel = new StackPanel();
            bool clean = errors.Count == 0 && (!wantedPages || liveUrl != null);
            panel.Children.Add(Ui.Label(clean ? "The web app was deployed." : "The web app was deployed, with problems.",
                13, bold: true, margin: new Thickness(0, 0, 0, 10)));

            panel.Children.Add(Ui.Label("Repository", 11, muted: true));
            if (repoUrl != null)
                panel.Children.Add(Ui.Link(repoUrl, () => Ui.OpenUrl(repoUrl), 13, new Thickness(0, 0, 0, 8)));
            panel.Children.Add(Ui.Label(
                total > 0 ? $"{pushed} of {total} files pushed." : $"{pushed} files pushed.",
                12, muted: true, margin: new Thickness(0, 0, 0, 8)));

            if (liveUrl != null)
            {
                panel.Children.Add(Ui.Label("Website (GitHub needs about a minute to build it the first time)", 11, muted: true));
                panel.Children.Add(Ui.Link(liveUrl, () => Ui.OpenUrl(liveUrl), 13, new Thickness(0, 0, 0, 8)));
            }
            else if (wantedPages)
            {
                var warn = Ui.Label(
                    "The website was NOT switched on: " + (pagesError ?? "GitHub refused to enable Pages.") +
                    " Give the token the Pages permission (fine-grained: Pages and Administration = Read and write; " +
                    "classic: the repo scope), or switch Pages on in the repository's Settings > Pages.",
                    12, margin: new Thickness(0, 0, 0, 8));
                warn.Foreground = Ui.Bad;
                panel.Children.Add(warn);
            }

            if (errors.Count > 0)
            {
                var warn = Ui.Label($"{errors.Count} file(s) were not pushed. First: {errors[0]}", 12,
                    margin: new Thickness(0, 0, 0, 8));
                warn.Foreground = Ui.Bad;
                panel.Children.Add(warn);
            }

            AppRequest.Set("deploy", JsonSerializer.Serialize(new
            {
                repository_url = repoUrl, production_url = liveUrl, files_pushed = pushed, files_total = total,
                app_dir = input.AppDir, pages_error = pagesError, push_errors = errors,
            }));

            var open = Ui.Primary(liveUrl != null ? "Open the website" : "Open the repository", 170);
            var close = Ui.Secondary("Close", 90, isCancel: true);
            panel.Children.Add(Ui.Buttons(open, close));
            var window = Ui.Dialog(Title, panel, 520);
            open.Click += (_, _) => Ui.OpenUrl(liveUrl ?? repoUrl);
            close.Click += (_, _) => window.Close();
            if (wasHidden)
                Ui.Notify("Salah MCP — Deploy finished", liveUrl ?? repoUrl ?? "The files were pushed.");
            window.ShowDialog();
        }
    }
}
