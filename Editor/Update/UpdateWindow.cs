using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DTech.LinkGuard.Editor.Update
{
    internal sealed class UpdateWindow : EditorWindow
    {
        private const string WindowTitle = "Link Guard Update";
        private const string ShownKey = "DTech.LinkGuard.Update.Shown";
        private const float WindowWidth = 700;
        private const float WindowHeight = 600;

        private Label _headline;
        private Label _versions;
        private ScrollView _notes;
        private Button _update;
        private Button _check;
        private Button _skipVersion;
        private Button _skipAlways;
        private Button _enableChecks;
        private CancellationTokenSource _loading;
        private Version _notesVersion;

        [MenuItem("Tools/DTech/Link Guard/Check Update")]
        private static void CheckFromMenu()
        {
            Open();
            _ = PackageUpdates.RecheckAsync();
        }

        [InitializeOnLoadMethod]
        private static void CheckOnLoad()
        {
            if (!Application.isBatchMode && !UpdateSkips.IsAlwaysSuppressed)
            {
                EditorApplication.delayCall += StartAutoCheck;
            }
        }

        private static void StartAutoCheck()
        {
            PackageUpdates.OnChanged -= AutoCheckChangedHandler;
            PackageUpdates.OnChanged += AutoCheckChangedHandler;
            PackageUpdates.EnsureChecked();
            AutoCheckChangedHandler();
        }

        private static void AutoCheckChangedHandler()
        {
            UpdateStatus status = PackageUpdates.Status;
            if (status == UpdateStatus.Unknown || status == UpdateStatus.Checking)
            {
                return;
            }

            PackageUpdates.OnChanged -= AutoCheckChangedHandler;
            if (status == UpdateStatus.Available &&
                !SessionState.GetBool(ShownKey, false) && !UpdateSkips.IsSuppressed(PackageUpdates.Latest))
            {
                Open();
            }
        }

        private static void Open()
        {
            var window = GetWindow<UpdateWindow>(true, WindowTitle);
            window.minSize = new Vector2(440, 400);
            Rect position = window.position;
            position.width = Mathf.Max(position.width, WindowWidth);
            position.height = Mathf.Max(position.height, WindowHeight);
            window.position = position;
            window.Show();
            SessionState.SetBool(ShownKey, true);
        }

        private void OnEnable()
        {
            PackageUpdates.OnChanged -= Refresh;
            PackageUpdates.OnChanged += Refresh;
        }

        private void OnDisable()
        {
            PackageUpdates.OnChanged -= Refresh;
            CancelLoading();
            _notesVersion = null;
            _notes = null;
        }

        public void CreateGUI()
        {
            CancelLoading();
            _notesVersion = null;
            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.paddingLeft = 20;
            root.style.paddingRight = 20;
            root.style.paddingTop = 18;
            root.style.paddingBottom = 18;

            Label title = CreateText("Link Guard", 30, FontStyle.Bold);
            root.Add(title);
            _headline = CreateText(string.Empty, 17, FontStyle.Bold);
            _headline.style.marginTop = 12;
            root.Add(_headline);
            _versions = CreateText(string.Empty, 13, FontStyle.Normal);
            _versions.style.marginTop = 5;
            _versions.style.marginBottom = 16;
            root.Add(_versions);

            Label changelogTitle = CreateText("What's new", 15, FontStyle.Bold);
            changelogTitle.style.marginBottom = 6;
            root.Add(changelogTitle);
            _notes = new ScrollView(ScrollViewMode.Vertical)
            {
                horizontalScrollerVisibility = ScrollerVisibility.Hidden
            };
            _notes.style.flexGrow = 1;
            _notes.style.minHeight = 0;
            NoteStyles.ApplyFrame(_notes);
            root.Add(_notes);

            var actions = new VisualElement();
            actions.style.marginTop = 12;
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.flexWrap = Wrap.Wrap;
            _check = CreateButton("Check again", CheckClickHandler);
            _skipVersion = CreateButton("Skip version", SkipVersionClickHandler);
            _skipAlways = CreateButton("Skip always", SkipAlwaysClickHandler);
            _enableChecks = CreateButton("Enable automatic checks", EnableChecksClickHandler);
            actions.Add(_check);
            actions.Add(_skipVersion);
            actions.Add(_skipAlways);
            actions.Add(_enableChecks);
            root.Add(actions);

            var footer = new VisualElement();
            footer.style.marginTop = 6;
            footer.style.flexDirection = FlexDirection.Row;
            var releases = CreateButton("Open releases", () => Application.OpenURL(GitHubApi.ReleasesPage));
            footer.Add(releases);
            footer.Add(CreateButton("Close", Close));
            _update = CreateButton("Update", UpdateClickHandler);
            _update.style.flexGrow = 1;
            _update.style.backgroundColor = (Color)new Color32(0x37, 0x76, 0x50, 0xFF);
            _update.style.color = Color.white;
            _update.tooltip = "Install the new version through Unity Package Manager.";
            footer.Add(_update);
            root.Add(footer);

            PackageUpdates.EnsureChecked();
            Refresh();
        }

        private static Label CreateText(string text, int fontSize, FontStyle fontStyle)
        {
            Label label = NoteStyles.PlainLabel(text, NoteStyles.Text);
            label.style.fontSize = fontSize;
            label.style.unityFontStyleAndWeight = fontStyle;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexShrink = 0;
            return label;
        }

        private static Button CreateButton(string label, Action action)
        {
            var button = new Button(action) { text = label };
            button.style.minHeight = 32;
            return button;
        }

        private static string Describe(Version version)
        {
            return version == null ? "—" : $"v{version}";
        }

        private void Refresh()
        {
            if (_notes == null)
            {
                return;
            }

            UpdateStatus status = PackageUpdates.Status;
            bool available = status == UpdateStatus.Available;
            bool busy = status == UpdateStatus.Checking || status == UpdateStatus.Installing;
            _headline.text = status switch
            {
                UpdateStatus.Available when PackageUpdates.InstallFailed => "Update failed — try again or open Package Manager",
                UpdateStatus.Available => $"Link Guard {Describe(PackageUpdates.Latest)} is available",
                UpdateStatus.Checking => "Checking for updates…",
                UpdateStatus.Installing => $"Updating to {Describe(PackageUpdates.Latest)}…",
                UpdateStatus.UpToDate => "You're up to date",
                UpdateStatus.Unsupported => "Automatic updates unavailable",
                UpdateStatus.Failed => "Update check failed",
                _ => "Check for updates",
            };

            _versions.text =
                $"Installed: {PackageUpdates.CurrentText ?? "—"}    Latest: {Describe(PackageUpdates.Latest)}";
            _update.text = status == UpdateStatus.Installing ? "Updating…" : "Update";
            _update.SetEnabled(available);
            _check.SetEnabled(!busy);
            _skipVersion.SetEnabled(available);
            _skipAlways.SetEnabled(!busy);
            _enableChecks.SetEnabled(!busy && UpdateSkips.IsSuppressed(PackageUpdates.Latest));

            if (available)
            {
                if (_notesVersion != PackageUpdates.Latest)
                {
                    CancelLoading();
                    _notesVersion = PackageUpdates.Latest;
                    _loading = new CancellationTokenSource();
                    _ = LoadNotesAsync(PackageUpdates.Current, PackageUpdates.Latest, _loading.Token, PackageUpdates.CurrentIsPrerelease);
                }
                return;
            }

            if (status == UpdateStatus.Installing)
            {
                return;
            }

            CancelLoading();
            _notesVersion = null;
            string message = status switch
            {
                UpdateStatus.Checking => "Looking for the latest compatible stable release…",
                UpdateStatus.UpToDate => "No newer compatible stable version is available.",
                UpdateStatus.Unsupported =>
                    "Install Link Guard directly via Package Manager (official Git URL or registry). " +
                    "Local, embedded and Assets installations must be updated manually.",
                UpdateStatus.Failed => "Could not verify a compatible release. Check again, or open the releases page for details.",
                _ => "Use Check again to refresh the release feed.",
            };
            ShowMessage(message);
        }

        private async Task LoadNotesAsync(Version current, Version latest, CancellationToken cancellationToken, bool currentPrerelease)
        {
            ShowMessage("Loading release notes…");
            try
            {
                List<ReleaseNote> notes = await ReleaseNotesLoader.LoadAsync(current, latest, cancellationToken, currentPrerelease);
                if (!cancellationToken.IsCancellationRequested)
                {
                    ShowNotes(notes);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested ||
                EditorRequests.Lifetime.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    ShowMessage("Failed to load release notes. Open the releases page for details.");
                }
            }
        }

        private void ShowNotes(List<ReleaseNote> notes)
        {
            if (notes.Count == 0)
            {
                ShowMessage("No release notes are published for these versions.");
                return;
            }

            _notes.Clear();
            foreach (ReleaseNote note in notes)
            {
                string title = $"v{note.Version}";
                if (!string.IsNullOrWhiteSpace(note.Title) && note.Title.Trim() != title)
                {
                    title += $"  —  {note.Title.Trim()}";
                }

                Label header = CreateText(title, 15, FontStyle.Bold);
                header.style.marginTop = 10;
                header.style.marginLeft = 10;
                header.style.marginRight = 10;
                _notes.Add(header);

                var body = new ReleaseNotesView();
                body.SetText(string.IsNullOrWhiteSpace(note.Body) ? "_No description._" : note.Body);
                _notes.Add(body);
            }
        }

        private void ShowMessage(string message)
        {
            _notes.Clear();
            Label label = NoteStyles.PlainLabel(message, NoteStyles.Muted);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginTop = 10;
            label.style.marginLeft = 10;
            label.style.marginRight = 10;
            _notes.Add(label);
        }

        private void CancelLoading()
        {
            if (_loading == null)
            {
                return;
            }

            _loading.Cancel();
            _loading.Dispose();
            _loading = null;
        }

        private void CheckClickHandler()
        {
            _notesVersion = null;
            CancelLoading();
            _ = PackageUpdates.RecheckAsync();
        }

        private void SkipVersionClickHandler()
        {
            UpdateSkips.SkipVersion(PackageUpdates.Latest);
            Close();
        }

        private void SkipAlwaysClickHandler()
        {
            UpdateSkips.SkipAlways();
            Close();
        }

        private void EnableChecksClickHandler()
        {
            UpdateSkips.Reset();
            Refresh();
        }

        private void UpdateClickHandler()
        {
            _ = PackageUpdates.InstallAsync(EditorRequests.Lifetime);
        }
    }
}
