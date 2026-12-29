using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FountOfHopeStudyBiblePC.Models;
using FountOfHopeStudyBiblePC.Services;
using FountOfHopeStudyBiblePC.ViewModels;
using FountOfHopeStudyBiblePC.Views;

namespace FountOfHopeStudyBiblePC.Controls
{
    public partial class IndependentMultiVersionReader : UserControl, IWordHighlightHost
    {
        private PassageSelection _primaryCurrent;
        private PassageSelection _secondaryCurrent;
        private readonly int? _targetVerse;
        private int? _secondaryTargetVerse;
        private readonly DatabaseHelper? _databaseHelper;
        private readonly DatabaseHelper? _secondaryDatabaseHelper;
        private readonly DatabaseHelper? _subheadingsDbHelper;
        private readonly Dictionary<(int book, int chapter), List<VerseContent>> _primaryLoadedVerses;
        private readonly Dictionary<(int book, int chapter), List<VerseContent>> _secondaryLoadedVerses;
        private readonly AppViewModel _viewModel;
        private readonly Action<PassageSelection> _onPrimaryPassageChange;
        private readonly Action<PassageSelection> _onSecondaryPassageChange;
        private readonly Action _onScheduleFade;
        private readonly Action<string> _onPrimaryWordPress;
        private readonly Action<string> _onSecondaryWordPress;
        private readonly Action<string, int, bool> _onStrongsPress;
        private readonly Action<string, int, int, int, bool> _onTagPress;
        private readonly Action<Verse, PassageSelection, bool> _onVerseLongPress;
        private readonly Action<int, int, int, bool> _onCrossRefClick;
        private readonly DatabaseHelper? _crossRefHelper;
        private readonly int _refreshKey;
        private readonly Action<int, int, int> _onVerseCommentaryClick;
        private readonly Action _onWordHighlightAction;
        private readonly Action? _onBack;
        private readonly Action<Screen>? _onScreenChange;

        private ChapterView? _primaryView;
        private ChapterView? _secondaryView;
        private ReaderAppBar? _primaryBar;
        private ReaderAppBar? _secondaryBar;

        // Track the WrapPane grids so we can remove only the secondary pane
        // on secondary chapter navigation without touching the primary pane.
        private Grid? _primaryWrap;
        private Grid? _secondaryWrap;

        // Only pass a target verse to newly-built ChapterViews on the first
        // BuildLayout. Subsequent layout flips restore saved scroll positions
        // instead of re-scrolling to the original target.
        private bool _hasInitialScrollApplied;

        private ChapterView? _activePane;

        public IndependentMultiVersionReader(
            PassageSelection primaryCurrent,
            PassageSelection secondaryCurrent,
            int? targetVerse,
            int? secondaryTargetVerse,
            DatabaseHelper? databaseHelper,
            DatabaseHelper? secondaryDatabaseHelper,
            DatabaseHelper? subheadingsDbHelper,
            Dictionary<(int book, int chapter), List<VerseContent>> primaryLoadedVerses,
            Dictionary<(int book, int chapter), List<VerseContent>> secondaryLoadedVerses,
            AppViewModel viewModel,
            Action<PassageSelection> onPrimaryPassageChange,
            Action<PassageSelection> onSecondaryPassageChange,
            Action onScheduleFade,
            Action<string> onPrimaryWordPress,
            Action<string> onSecondaryWordPress,
            Action<string, int, bool> onStrongsPress,
            Action<string, int, int, int, bool> onTagPress,
            Action<Verse, PassageSelection, bool> onVerseLongPress,
            Action<int, int, int, bool> onCrossRefClick,
            DatabaseHelper? crossRefHelper,
            int refreshKey,
            Action<int, int, int> onVerseCommentaryClick,
            Action onWordHighlightAction,
            Action? onBack = null,
            Action<Screen>? onScreenChange = null)
        {
            InitializeComponent();

            _primaryCurrent = primaryCurrent;
            _secondaryCurrent = secondaryCurrent;
            _targetVerse = targetVerse;
            _secondaryTargetVerse = secondaryTargetVerse;
            _databaseHelper = databaseHelper;
            _secondaryDatabaseHelper = secondaryDatabaseHelper;
            _subheadingsDbHelper = subheadingsDbHelper;
            _primaryLoadedVerses = primaryLoadedVerses;
            _secondaryLoadedVerses = secondaryLoadedVerses;
            _viewModel = viewModel;
            _onPrimaryPassageChange = onPrimaryPassageChange;
            _onSecondaryPassageChange = onSecondaryPassageChange;
            _onScheduleFade = onScheduleFade;
            _onPrimaryWordPress = onPrimaryWordPress;
            _onSecondaryWordPress = onSecondaryWordPress;
            _onStrongsPress = onStrongsPress;
            _onTagPress = onTagPress;
            _onVerseLongPress = onVerseLongPress;
            _onCrossRefClick = onCrossRefClick;
            _crossRefHelper = crossRefHelper;
            _refreshKey = refreshKey;
            _onVerseCommentaryClick = onVerseCommentaryClick;
            _onWordHighlightAction = onWordHighlightAction;
            _onBack = onBack;
            _onScreenChange = onScreenChange;

            Preload(_primaryCurrent, primaryLoadedVerses, databaseHelper);
            Preload(_secondaryCurrent, secondaryLoadedVerses, secondaryDatabaseHelper);

            BuildLayout();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
            => _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        private void OnUnloaded(object sender, RoutedEventArgs e)
            => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        private void OnViewModelPropertyChanged(object? sender,
            System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AppViewModel.MultiViewLayout))
                Dispatcher.BeginInvoke(new Action(BuildLayout),
                    DispatcherPriority.Background);
        }

        public void SetSecondaryPassage(PassageSelection passage)
        {
            _secondaryCurrent = passage;
            _secondaryTargetVerse = passage.Verse;

            Preload(passage, _secondaryLoadedVerses, _secondaryDatabaseHelper);

            // Only the secondary pane changes. Leave the primary pane alone
            // so its scroll position and rendered content are preserved.
            RebuildSecondaryPane();
        }

        private void Preload(
            PassageSelection passage,
            Dictionary<(int book, int chapter), List<VerseContent>> cache,
            DatabaseHelper? db)
        {
            var key = (passage.BookNumber, passage.Chapter);
            if (cache.ContainsKey(key)) return;

            var content = new List<VerseContent>();
            if (db != null)
            {
                var verses = db.GetVerses(passage.BookNumber, passage.Chapter) ?? [];
                var subheadings = _subheadingsDbHelper?.GetSubheadings(
                                      passage.BookNumber, passage.Chapter) ?? new List<Subheading>();

                var subByVerse = new Dictionary<int, List<Subheading>>();
                foreach (var s in subheadings)
                {
                    if (!subByVerse.TryGetValue(s.Verse, out var list))
                        subByVerse[s.Verse] = list = new List<Subheading>();
                    list.Add(s);
                }

                foreach (var v in verses.OrderBy(v => v.VerseNumber))
                {
                    if (subByVerse.TryGetValue(v.VerseNumber, out var subs))
                        foreach (var s in subs)
                            content.Add(new VerseContent.SubheadingVal(s));

                    content.Add(new VerseContent.VerseVal(v with
                    {
                        BookName = passage.BookName,
                        Chapter = passage.Chapter,
                    }));
                }
            }
            cache[key] = content;
        }

        private void BuildLayout()
        {
            // Capture current scroll positions before the tree is cleared so
            // a layout flip (horizontal ↔ vertical) preserves the reader's
            // place. On the very first build both are null and the target
            // verse below handles initial positioning.
            var primaryInfo = _primaryView?.GetTopVerseInfo();
            var secondaryInfo = _secondaryView?.GetTopVerseInfo();

            RootGrid.Children.Clear();
            RootGrid.ColumnDefinitions.Clear();
            RootGrid.RowDefinitions.Clear();

            _primaryView = null;
            _secondaryView = null;
            _primaryBar = null;
            _secondaryBar = null;
            _primaryWrap = null;
            _secondaryWrap = null;

            var dividerBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

            if (_viewModel.MultiViewLayout == "horizontal")
            {
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
                RootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var divider = new Border { Background = dividerBrush };
                Grid.SetColumn(divider, 1);
                RootGrid.Children.Add(divider);
            }
            else
            {
                RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
                RootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                var divider = new Border { Background = dividerBrush };
                Grid.SetRow(divider, 1);
                RootGrid.Children.Add(divider);
            }

            // First build uses the initial target verses. Subsequent layout
            // flips pass null so the new ChapterViews don't re-scroll, and
            // RestoreScrollAfterRebuild puts them back where they were.
            int? primaryTarget = _hasInitialScrollApplied ? null : _targetVerse;
            int? secondaryTarget = _hasInitialScrollApplied ? null : _secondaryTargetVerse;

            BuildPrimaryPane(primaryTarget);
            BuildSecondaryPane(secondaryTarget);
            _hasInitialScrollApplied = true;

            RestoreScrollAfterRebuild(primaryInfo, secondaryInfo);
        }

        private void RestoreScrollAfterRebuild(
            (int verseIndex, double offsetFromTop)? primaryInfo,
            (int verseIndex, double offsetFromTop)? secondaryInfo)
        {
            // Run at Loaded priority — after the new ChapterViews have
            // finished their layout pass — then scroll each back to the
            // offset that was captured before the tree was cleared.
            if (primaryInfo is { } p)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _primaryView?.ScrollToVerseOffset(p.verseIndex, p.offsetFromTop);
                }), DispatcherPriority.Loaded);
            }
            if (secondaryInfo is { } s)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _secondaryView?.ScrollToVerseOffset(s.verseIndex, s.offsetFromTop);
                }), DispatcherPriority.Loaded);
            }
        }

        private void RebuildSecondaryPane()
        {
            if (_secondaryWrap != null)
            {
                RootGrid.Children.Remove(_secondaryWrap);
                _secondaryWrap = null;
            }
            _secondaryView = null;
            _secondaryBar = null;

            // Fresh target verse for the newly displayed secondary chapter.
            BuildSecondaryPane(_secondaryTargetVerse);
        }

        private void BuildPrimaryPane(int? targetVerse)
        {
            var pk = (_primaryCurrent.BookNumber, _primaryCurrent.Chapter);
            _primaryLoadedVerses.TryGetValue(pk, out var content);
            content ??= [];

            _primaryView = new ChapterView(
                passage: _primaryCurrent,
                content: content,
                viewModel: _viewModel,
                isCurrentPage: true,
                targetVerse: targetVerse,
                versionAbbr: _viewModel.CurrentVersionAbbr,
                isPrimary: true,
                databaseHelper: _databaseHelper,
                crossRefHelper: _crossRefHelper,
                onVerseLongPress: (v, p) => _onVerseLongPress(v, p, true),
                onCrossRefClick: _onCrossRefClick,
                onVerseCommentaryClick: _onVerseCommentaryClick,
                onWordPress: _onPrimaryWordPress,
                onStrongsPress: _onStrongsPress,
                onTagPress: _onTagPress,
                onWordHighlightAction: _onWordHighlightAction,
                onInitialScrollComplete: () => { },
                onThemeToggle: () => _viewModel.DarkTheme = !_viewModel.DarkTheme,
                onColorLensClick: () => _viewModel.ShowColorThemeDialog = true,
                onScreenChange: _ => { },
                scrollSyncEnabled: _viewModel.ScrollSync,
                markerColor: _viewModel.WordMarkerColor,
                onPassageChange: _onPrimaryPassageChange);

            _primaryBar = new ReaderAppBar(_viewModel, ReaderAppBarPane.Primary);
            _primaryBar.UpdatePassage(_primaryCurrent, _viewModel.CurrentVersionAbbr);
            _primaryBar.BibleIconClicked += () => _viewModel.ShowNavigationModal = true;
            _primaryBar.VersionClicked += () => _viewModel.ShowPrimaryVersionDropdown = true;
            _primaryBar.ThemeToggled += () => _viewModel.DarkTheme = !_viewModel.DarkTheme;
            _primaryBar.ColorLensClicked += () => _viewModel.ShowColorThemeDialog = true;
            _primaryBar.BackRequested += () => _onBack?.Invoke();
            _primaryBar.ScreenRequested += screen => _onScreenChange?.Invoke(screen);
            _primaryBar.PassageChangeRequested += _onPrimaryPassageChange;

            var pane = WrapPane(_primaryBar, _primaryView);
            if (_viewModel.MultiViewLayout == "horizontal") Grid.SetColumn(pane, 0);
            else Grid.SetRow(pane, 0);
            _primaryWrap = pane;
            RootGrid.Children.Add(pane);
        }

        private void BuildSecondaryPane(int? targetVerse)
        {
            var sk = (_secondaryCurrent.BookNumber, _secondaryCurrent.Chapter);
            _secondaryLoadedVerses.TryGetValue(sk, out var content);
            content ??= [];

            _secondaryView = new ChapterView(
                passage: _secondaryCurrent,
                content: content,
                viewModel: _viewModel,
                isCurrentPage: true,
                targetVerse: targetVerse,
                versionAbbr: _viewModel.SecondaryVersionAbbr,
                isPrimary: false,
                databaseHelper: _secondaryDatabaseHelper,
                crossRefHelper: _crossRefHelper,
                onVerseLongPress: (v, p) => _onVerseLongPress(v, p, false),
                onCrossRefClick: _onCrossRefClick,
                onVerseCommentaryClick: _onVerseCommentaryClick,
                onWordPress: _onSecondaryWordPress,
                onStrongsPress: _onStrongsPress,
                onTagPress: _onTagPress,
                onWordHighlightAction: _onWordHighlightAction,
                onInitialScrollComplete: () => { },
                onThemeToggle: () => _viewModel.DarkTheme = !_viewModel.DarkTheme,
                onColorLensClick: () => _viewModel.ShowColorThemeDialog = true,
                onScreenChange: _ => { },
                scrollSyncEnabled: _viewModel.ScrollSync,
                markerColor: _viewModel.WordMarkerColor,
                onPassageChange: _onSecondaryPassageChange);

            _secondaryBar = new ReaderAppBar(_viewModel, ReaderAppBarPane.Secondary);
            _secondaryBar.UpdatePassage(_secondaryCurrent, _viewModel.SecondaryVersionAbbr);
            _secondaryBar.BibleIconClicked += () => _viewModel.ShowSecondaryNavigationModal = true;
            _secondaryBar.VersionClicked += () => _viewModel.ShowSecondaryVersionDropdown = true;
            _secondaryBar.PassageChangeRequested += _onSecondaryPassageChange;

            var pane = WrapPane(_secondaryBar, _secondaryView);
            if (_viewModel.MultiViewLayout == "horizontal") Grid.SetColumn(pane, 2);
            else Grid.SetRow(pane, 2);
            _secondaryWrap = pane;
            RootGrid.Children.Add(pane);
        }

        private static Grid WrapPane(FrameworkElement appBar, FrameworkElement content)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(appBar, 0);
            grid.Children.Add(appBar);
            Grid.SetRow(content, 1);
            grid.Children.Add(content);
            return grid;
        }

        public bool BeginWordDrag(Point positionInHost)
        {
            var pane = FindPaneAt(positionInHost);
            if (pane == null) return false;
            var local = this.TranslatePoint(positionInHost, pane);
            if (!pane.BeginWordDrag(local)) return false;
            _activePane = pane;
            return true;
        }

        public void UpdateWordDrag(Point positionInHost)
        {
            if (_activePane == null) return;
            _activePane.UpdateWordDrag(this.TranslatePoint(positionInHost, _activePane));
        }

        public void CommitWordDrag()
        {
            _activePane?.CommitWordDrag();
            _activePane = null;
        }

        public void CancelWordDrag()
        {
            _activePane?.CancelWordDrag();
            _activePane = null;
        }

        private ChapterView? FindPaneAt(Point positionInHost)
        {
            if (InputHitTest(positionInHost) is not DependencyObject hit) return null;

            var current = hit;
            while (current != null)
            {
                if (ReferenceEquals(current, _primaryView)) return _primaryView;
                if (ReferenceEquals(current, _secondaryView)) return _secondaryView;
                current = GetSafeParent(current);
            }
            return null;
        }

        private static DependencyObject? GetSafeParent(DependencyObject current)
        {
            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                return VisualTreeHelper.GetParent(current);
            if (current is FrameworkContentElement fce) return fce.Parent;
            if (current is ContentElement ce) return ContentOperations.GetParent(ce);
            return null;
        }
    }
}