using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using Forms = System.Windows.Forms;
using CinemaAtlas.Core;

namespace CinemaAtlas.App;

public partial class MainWindow : Window
{
    private readonly CinemaDatabase _database;
    private readonly SettingsStore _settingsStore;
    private readonly ObservableCollection<ImportCreditRow> _personWorkRows = [];
    private readonly ObservableCollection<RankingOption> _rankingOptions = [];
    private IReadOnlyList<MediaWork> _allWorks = [];
    private IReadOnlyList<PersonSearchResult> _people = [];
    private PersonSearchResult? _selectedPerson;
    private MediaWork? _selectedDetailsWork;
    private MetadataSettings _settings = new();
    private CatalogService _service;
    private bool _loaded;
    private IReadOnlyList<string> _lastScanMessages = [];
    private IReadOnlyList<MatchReviewItem> _pendingMatchReviews = [];

    public MainWindow()
    {
        InitializeComponent();
        var dataRoot = string.IsNullOrWhiteSpace(App.DataRoot) ? ResolveDataRoot() : App.DataRoot;
        _database = new CinemaDatabase(dataRoot);
        _settingsStore = new SettingsStore(dataRoot);
        _service = BuildService(_settings);
        NavigationList.SelectedIndex = 0;

        PersonRoleCombo.ItemsSource = new[]
        {
            new RoleOption(UiText.AllRoles, null),
            new RoleOption("\u6F14\u5458", CreditRole.Actor),
            new RoleOption("\u5BFC\u6F14", CreditRole.Director),
            new RoleOption("\u7F16\u5267", CreditRole.Writer),
            new RoleOption("\u5236\u7247", CreditRole.Producer),
            new RoleOption("\u914D\u97F3", CreditRole.VoiceActor),
            new RoleOption("\u4E3B\u521B", CreditRole.Creator)
        };
        PersonRoleCombo.SelectedIndex = 0;

        RankingMetricCombo.ItemsSource = _rankingOptions;
        foreach (var metric in new[]
        {
            MetricKind.ImdbRating, MetricKind.ImdbVotes, MetricKind.DoubanRating, MetricKind.DoubanVotes,
            MetricKind.TmdbRating, MetricKind.TmdbVotes, MetricKind.TmdbPopularity, MetricKind.MaoyanBoxOffice,
            MetricKind.MaoyanWantToWatch, MetricKind.KobisAudience, MetricKind.KobisBoxOffice,
            MetricKind.PersonalPlayCount, MetricKind.PersonalCompletedCount, MetricKind.PersonalCompletionRate,
            MetricKind.PersonalWatchMinutes, MetricKind.PersonalFavoriteCount, MetricKind.PersonalRecentHeat
        }) _rankingOptions.Add(new(DisplayNames.Metric(metric), metric));
        RankingMetricCombo.SelectedIndex = 0;
        PersonWorksGrid.ItemsSource = _personWorkRows;
        DataPathText.Text = $"\u6570\u636E\u76EE\u5F55\uFF1A{dataRoot}";
    }

    private void NavigationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavigationList.SelectedItem is not ListBoxItem item || !int.TryParse(item.Tag?.ToString(), out var index)) return;
        MainTabs.SelectedIndex = index;
        PageTitleText.Text = index switch
        {
            0 => UiText.HomeTab,
            1 => UiText.PeopleTab,
            2 => UiText.LibraryTab,
            3 => UiText.RankingTab,
            4 => UiText.SettingsTab,
            _ => UiText.HomeTab
        };
        PageSubtitleText.Text = index switch
        {
            0 => UiText.HomeSubtitle,
            1 => UiText.PeopleSubtitle,
            2 => UiText.LibrarySubtitle,
            3 => UiText.RankingSubtitle,
            4 => UiText.SettingsSubtitle,
            _ => UiText.HomeSubtitle
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            _settings = await _settingsStore.LoadAsync();
            _service = BuildService(_settings);
            await _service.InitializeAsync();
            if (!(await _service.GetWorksAsync()).Any()) await _service.SeedDemoAsync();
            await RefreshAllAsync();
            HomeMessageText.Text = "\u8D44\u6599\u5E93\u5DF2\u5C31\u7EEA\uFF1A\u53EF\u4EE5\u5148\u641C\u7D22\u4EBA\u7269\u5EFA\u7ACB\u5728\u7EBF\u8D44\u6599\uFF0C\u518D\u7528\u7ED1\u5B9A\u6587\u4EF6\u6216\u626B\u63CF\u672C\u5730\u8865\u5145\u5F71\u7247\u3002";
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            ShowError("\u542F\u52A8\u8D44\u6599\u5E93\u5931\u8D25", ex);
        }
    }

    private async void ImportDemoData_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
    {
        await _service.SeedDemoAsync();
        await RefreshAllAsync();
        HomeMessageText.Text = "\u5DF2\u5BFC\u5165\u6A21\u62DF\u8D44\u6599\uFF1A\u8BFA\u5170\u3001\u5468\u661F\u9A70\u3001\u65E5\u97E9\u52A8\u753B\u3001\u6B27\u7F8E\u7535\u5F71\u548C\u591A\u5B63\u7535\u89C6\u5267\u3002";
    });

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(RefreshAllAsync);

    private async void RefreshAllMetadata_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
    {
        var total = (await _service.GetWorksAsync()).Count;
        var refreshed = await _service.RefreshAllWorksAsync();
        await RefreshAllAsync();
        HomeMessageText.Text = total == 0
            ? "\u5F53\u524D\u6CA1\u6709\u53EF\u5237\u65B0\u7684\u4F5C\u54C1\u3002"
            : $"\u5DF2\u5237\u65B0 {refreshed}/{total} \u9879\u8D44\u6599\uFF1B\u6D77\u62A5\u3001\u80CC\u666F\u56FE\u548C\u8BE6\u7EC6\u5B57\u6BB5\u4F1A\u4FDD\u5B58\u5230\u672C\u5730\u3002";
    });

    private async Task RefreshAllAsync()
    {
        _allWorks = await _service.GetWorksAsync();
        _people = await _service.SearchPeopleAsync("");
        PeopleGrid.ItemsSource = _people;
        RefreshLibraryView();
        await RefreshRankingsAsync();
        WorksCountText.Text = _allWorks.Count.ToString();
        PeopleCountText.Text = _people.Count.ToString();
        OnlineOnlyCountText.Text = _allWorks.Count(x => x.Availability == LocalAvailability.None).ToString();
        FilesCountText.Text = _allWorks.Sum(x => x.Files.Count).ToString();
        RefreshHomeCharts();
        SourcesList.ItemsSource = _service.DescribeSources(_settings);
    }

    private void RefreshHomeCharts()
    {
        var kindSegments = new List<PieChartSegment>
        {
            new(UiText.Movie, _allWorks.Count(x => x.Kind == MediaKind.Movie), MediaBrushes.CornflowerBlue),
            new(UiText.Series, _allWorks.Count(x => x.Kind == MediaKind.Series), MediaBrushes.MediumPurple)
        }.Where(x => x.Value > 0).ToList();

        var availabilitySegments = new[]
        {
            new PieChartSegment(UiText.NoLocalFile, _allWorks.Count(x => x.Availability == LocalAvailability.None), MediaBrushes.SlateGray),
            new PieChartSegment(UiText.PartialLocal, _allWorks.Count(x => x.Availability == LocalAvailability.Partial), MediaBrushes.Goldenrod),
            new PieChartSegment(UiText.CompleteLocal, _allWorks.Count(x => x.Availability == LocalAvailability.Complete), MediaBrushes.MediumSeaGreen),
            new PieChartSegment(UiText.MissingFile, _allWorks.Count(x => x.Availability == LocalAvailability.Missing), MediaBrushes.IndianRed)
        }.Where(x => x.Value > 0).ToList();

        var countryGroups = _allWorks
            .SelectMany(x => x.Countries.Count == 0 ? [UiText.Unknown] : x.Countries)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.Count())
            .ToList();
        var countrySegments = countryGroups.Take(5)
            .Select((group, index) => new PieChartSegment(group.Key, group.Count(), ChartBrush(index)))
            .ToList();
        var remaining = countryGroups.Skip(5).Sum(x => x.Count());
        if (remaining > 0) countrySegments.Add(new(UiText.Other, remaining, MediaBrushes.LightSlateGray));

        SetChartData(KindPieChart, KindLegend, kindSegments);
        SetChartData(AvailabilityPieChart, AvailabilityLegend, availabilitySegments);
        SetChartData(CountryPieChart, CountryLegend, countrySegments);
    }

    private static void SetChartData(PieChartControl chart, ItemsControl legend, IReadOnlyList<PieChartSegment> segments)
    {
        var data = segments.Count == 0 ? [new PieChartSegment(UiText.NoData, 0, MediaBrushes.LightGray)] : segments;
        chart.Segments = data;
        legend.ItemsSource = data;
    }

    private static MediaBrush ChartBrush(int index) => (index % 5) switch
    {
        0 => MediaBrushes.CornflowerBlue,
        1 => MediaBrushes.MediumPurple,
        2 => MediaBrushes.MediumSeaGreen,
        3 => MediaBrushes.DarkOrange,
        _ => MediaBrushes.IndianRed
    };

    private async void SearchPerson_Click(object sender, RoutedEventArgs e) => await SearchPeopleAsync();

    private async void PersonSearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SearchPeopleAsync();
    }

    private async Task SearchPeopleAsync()
    {
        var query = PersonSearchBox.Text.Trim();
        if (query.Length == 0) { PersonMessageText.Text = "\u8BF7\u8F93\u5165\u4E2D\u6587\u540D\u3001\u539F\u6587\u540D\u6216\u522B\u540D\u3002"; return; }
        try
        {
            _people = await _service.SearchPeopleAsync(query);
            PeopleGrid.ItemsSource = _people;
            PersonMessageText.Text = _people.Count == 0 ? "\u6CA1\u6709\u627E\u5230\u672C\u5730\u6216\u5DF2\u914D\u7F6E\u5728\u7EBF\u8D44\u6599\u6E90\u7684\u4EBA\u7269\u3002" : $"\u627E\u5230 {_people.Count} \u4F4D\u4EBA\u7269\uFF1B\u9009\u62E9\u89D2\u8272\u540E\u53EF\u4EE5\u5BFC\u5165\u4F5C\u54C1\u3002";
            if (_people.Count > 0) PeopleGrid.SelectedIndex = 0;
        }
        catch (Exception ex) { ShowError("\u641C\u7D22\u4EBA\u7269\u5931\u8D25", ex); }
    }

    private async void PeopleGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        var selected = PeopleGrid.SelectedItem as PersonSearchResult;
        _selectedPerson = selected;
        if (selected is not null)
        {
            var details = await _service.GetPersonDetailsAsync(selected.Person);
            if (!Equals(PeopleGrid.SelectedItem, selected)) return;
            if (details is not null) _selectedPerson = selected with { Person = details };
        }
        SelectedPersonText.Text = _selectedPerson is null ? "\u8BF7\u9009\u62E9\u4EBA\u7269" : $"{_selectedPerson.Person.NameZh} \u00B7 {_selectedPerson.Person.OriginalName}";
        PersonProfilePanel.DataContext = _selectedPerson;
        PersonProfilePanel.Visibility = _selectedPerson is null ? Visibility.Collapsed : Visibility.Visible;
        PersonWorksGrid.Visibility = Visibility.Collapsed;
        PersonWorksToolbar.Visibility = Visibility.Collapsed;
        HidePersonWorkDetails();
        await LoadPersonWorksAsync();
        if (_selectedPerson is not null) ShowPersonDetailsDialog();
    }

    private async void PersonRoleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) await LoadPersonWorksAsync();
    }

    private async Task LoadPersonWorksAsync()
    {
        _personWorkRows.Clear();
        if (_selectedPerson is null) return;
        var role = (PersonRoleCombo.SelectedItem as RoleOption)?.Role;
        try
        {
            var credits = await _service.GetPersonCreditsAsync(_selectedPerson.Person, role);
            foreach (var group in credits.GroupBy(x => WorkKey(x.Work)))
            {
                var groupCredits = group.ToList();
                var first = groupCredits[0];
                var roles = string.Join("\u3001", groupCredits.Select(x => DisplayNames.CreditRole(x.Credit.Role)).Distinct());
                _personWorkRows.Add(new(first.Person, first.Work, groupCredits, roles));
            }
            PersonFooterText.Text = $"{_selectedPerson.Person.NameZh} \u00B7 \u5F53\u524D\u89D2\u8272\u4F5C\u54C1 {_personWorkRows.Count} \u9879\uFF1B\u52FE\u9009\u540E\u53EF\u4EE5\u5BFC\u5165\u6216\u6DFB\u52A0\u5230\u60F3\u770B\u3002";
        }
        catch (Exception ex) { ShowError("\u52A0\u8F7D\u4EBA\u7269\u4F5C\u54C1\u5931\u8D25", ex); }
    }

    private void ViewRelatedWorks_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPerson is null) return;
        PersonDialogWorksGrid.Visibility = Visibility.Visible;
        PersonDialogWorksGrid.Focus();
        PersonDetailsDialogScroll.ScrollToEnd();
    }

    private void BackToPersonProfile_Click(object sender, RoutedEventArgs e)
    {
        PersonWorksGrid.SelectedItem = null;
        HidePersonWorkDetails();
        PersonWorksToolbar.Visibility = Visibility.Collapsed;
        PersonWorksGrid.Visibility = Visibility.Collapsed;
        PersonProfilePanel.Visibility = _selectedPerson is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PersonWorksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PersonWorksGrid.SelectedItem is not ImportCreditRow row)
        {
            HidePersonWorkDetails();
            return;
        }

        _selectedDetailsWork = row.Work;
        HidePersonWorkDetails();
    }

    private void PersonWorksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PersonWorksGrid.SelectedItem is not ImportCreditRow row) return;
        var libraryWork = _allWorks.FirstOrDefault(x => x.Id == row.Work.Id);
        if (libraryWork is null)
        {
            PersonFooterText.Text = "\u8BF7\u5148\u5BFC\u5165\u8BE5\u4F5C\u54C1\uFF0C\u518D\u4ECE\u5F71\u89C6\u5E93\u6253\u5F00\u8BE6\u60C5\u3002";
            return;
        }

        NavigationList.SelectedIndex = 1;
        MainTabs.SelectedIndex = 2;
        RefreshLibraryView();
        WorksGrid.SelectedItem = libraryWork;
    }

    private void PersonDialogWorksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PersonDialogWorksGrid.SelectedItem is not ImportCreditRow row) return;
        _selectedDetailsWork = row.Work;
        ShowWorkDetailsDialog(row.Work);
    }

    private void PersonDialogWorksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PersonDialogWorksGrid.SelectedItem is ImportCreditRow row) ShowWorkDetailsDialog(row.Work);
    }

    private void ShowPersonDetailsDialog()
    {
        if (_selectedPerson is null) return;
        PersonDetailsDialog.DataContext = _selectedPerson;
        PersonDialogWorksGrid.ItemsSource = _personWorkRows;
        PersonDialogWorksGrid.SelectedItem = null;
        WorkDetailsDialog.Visibility = Visibility.Collapsed;
        PersonDetailsDialog.Visibility = Visibility.Visible;
        DetailOverlay.Visibility = Visibility.Visible;
    }

    private void ClosePersonDialog_Click(object sender, RoutedEventArgs e)
    {
        PeopleGrid.SelectedItem = null;
        PersonDialogWorksGrid.SelectedItem = null;
        CloseDetailOverlay();
    }

    private void ClosePersonWorkDetails_Click(object sender, RoutedEventArgs e)
    {
        PersonWorksGrid.SelectedItem = null;
        HidePersonWorkDetails();
    }

    private void HidePersonWorkDetails()
    {
        PersonWorkDetailsPanel.DataContext = null;
        PersonWorkDetailsPanel.Visibility = Visibility.Collapsed;
        PersonWorkSynopsisText.Text = "";
        PersonWorkOriginalSynopsisText.Text = "";
        PersonWorkNoFilesText.Visibility = Visibility.Visible;
        PersonWorkFilesList.Visibility = Visibility.Collapsed;
    }

    private void SelectAllWorks_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _personWorkRows) row.IsSelected = true;
        PersonWorksGrid.Items.Refresh();
        PersonDialogWorksGrid.Items.Refresh();
    }

    private void ClearWorksSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _personWorkRows) row.IsSelected = false;
        PersonWorksGrid.Items.Refresh();
        PersonDialogWorksGrid.Items.Refresh();
    }

    private async void ImportSelectedWorks_Click(object sender, RoutedEventArgs e) => await SetSelectedWorksStateAsync(false);
    private async void AddSelectedToWanted_Click(object sender, RoutedEventArgs e) => await SetSelectedWorksStateAsync(true);

    private async Task SetSelectedWorksStateAsync(bool wanted)
    {
        var selected = _personWorkRows.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0) { PersonMessageText.Text = "\u8BF7\u5148\u9009\u62E9\u4F5C\u54C1\u3002"; return; }
        await RunBusyAsync(async () =>
        {
            await _service.ImportPersonWorksAsync(selected.SelectMany(x => x.Credits));
            if (wanted)
            {
                foreach (var row in selected) await _service.SetWatchlistAsync(await ResolvePersistedWorkIdAsync(row.Work), WatchState.Wanted, UiText.AddToWanted);
            }
            CloseDetailOverlay();
            await RefreshAllAsync();
            PersonMessageText.Text = wanted ? $"\u5DF2\u5BFC\u5165\u5E76\u6DFB\u52A0 {selected.Count} \u9879\u5230\u60F3\u770B\u3002" : $"\u5DF2\u5BFC\u5165 {selected.Count} \u9879\u4F5C\u54C1\u8D44\u6599\u3002";
        });
    }

    private async void RefreshLibraryMetadata_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
    {
        var total = (await _service.GetWorksAsync()).Count;
        var refreshed = await _service.RefreshAllWorksAsync();
        await RefreshAllAsync();
        HomeMessageText.Text = total == 0
            ? "\u5F53\u524D\u6CA1\u6709\u53EF\u5237\u65B0\u7684\u4F5C\u54C1\u3002"
            : $"\u5DF2\u5237\u65B0 {refreshed}/{total} \u9879\u8D44\u6599\u3002";
    });
    private void LibraryFilterChanged(object sender, SelectionChangedEventArgs e) { if (_loaded) RefreshLibraryView(); }

    private void RefreshLibraryView()
    {
        var selectedId = (WorksGrid.SelectedItem as MediaWork)?.Id;
        var query = LibrarySearchBox.Text.Trim();
        var kind = (LibraryKindCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var availability = (LibraryAvailabilityCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var filtered = _allWorks.Where(x => string.IsNullOrWhiteSpace(query) || string.Join(" ", [x.TitleZh, x.OriginalTitle, x.CountryText, x.GenreText, string.Join(" ", x.Aliases)]).Contains(query, StringComparison.OrdinalIgnoreCase));
        if (kind == UiText.Movie) filtered = filtered.Where(x => x.Kind == MediaKind.Movie);
        if (kind == UiText.Series) filtered = filtered.Where(x => x.Kind == MediaKind.Series);
        if (availability is not null && availability != UiText.AllLocalStatus) filtered = filtered.Where(x => x.AvailabilityText == availability);
        var works = filtered.ToList();
        WorksGrid.ItemsSource = works;
        if (selectedId is Guid id && works.FirstOrDefault(x => x.Id == id) is { } selected)
        {
            WorksGrid.SelectedItem = selected;
        }
        else
        {
            HideWorkDetails();
        }
    }

    private void WorksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work)
        {
            HideWorkDetails();
            return;
        }

        _selectedDetailsWork = work;
        ShowWorkDetailsDialog(work);
    }

    private void CloseWorkDetails_Click(object sender, RoutedEventArgs e)
    {
        WorksGrid.SelectedItem = null;
        HideWorkDetails();
    }

    private void CloseWorkDialog_Click(object sender, RoutedEventArgs e)
    {
        WorksGrid.SelectedItem = null;
        RankingGrid.SelectedItem = null;
        PersonDialogWorksGrid.SelectedItem = null;
        CloseDetailOverlay();
    }

    private void ShowWorkDetailsDialog(MediaWork work, RankingRow? ranking = null)
    {
        _selectedDetailsWork = work;
        WorkDetailsDialog.DataContext = work;
        DoubanSubjectBox.Text = work.ExternalIds.GetValueOrDefault("\u8C46\u74E3") ?? "";
        DoubanSubjectMessageText.Text = "";
        WorkDetailsDialog.Visibility = Visibility.Visible;
        PersonDetailsDialog.Visibility = Visibility.Collapsed;
        DetailOverlay.Visibility = Visibility.Visible;
        WorkDialogSynopsisText.Text = string.IsNullOrWhiteSpace(work.SynopsisZh) ? UiText.NoData : work.SynopsisZh;
        WorkDialogOriginalSynopsisText.Text = string.IsNullOrWhiteSpace(work.OriginalSynopsis) || work.OriginalSynopsis == work.SynopsisZh
            ? ""
            : work.OriginalSynopsis;
        var hasFiles = work.Files.Count > 0;
        WorkDialogNoFilesText.Visibility = hasFiles ? Visibility.Collapsed : Visibility.Visible;
        WorkDialogFilesList.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;
        if (ranking is null)
        {
            WorkDialogRankingSummary.Visibility = Visibility.Collapsed;
            WorkDialogRankingValueText.Text = "";
            WorkDialogRankingSourceText.Text = "";
            WorkDialogRankingMarketText.Text = "";
            WorkDialogRankingCapturedText.Text = "";
        }
        else
        {
            WorkDialogRankingSummary.Visibility = Visibility.Visible;
            WorkDialogRankingValueText.Text = ranking.ValueText;
            WorkDialogRankingSourceText.Text = ranking.Source;
            WorkDialogRankingMarketText.Text = ranking.Market;
            WorkDialogRankingCapturedText.Text = $"{UiText.CapturedAtHeader}：{ranking.CapturedAt:yyyy-MM-dd HH:mm}";
        }
    }

    private void CloseDetailOverlay()
    {
        DetailOverlay.Visibility = Visibility.Collapsed;
        WorkDetailsDialog.Visibility = Visibility.Collapsed;
        PersonDetailsDialog.Visibility = Visibility.Collapsed;
        WorkDetailsDialog.DataContext = null;
        PersonDetailsDialog.DataContext = null;
    }

    private void DetailOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == DetailOverlay)
        {
            e.Handled = true;
            CloseDetailOverlay();
        }
    }

    private void DetailsDialogScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer || scrollViewer.ScrollableHeight <= 0)
        {
            return;
        }

        var targetOffset = scrollViewer.VerticalOffset - e.Delta / 3.0;
        targetOffset = Math.Max(0, Math.Min(scrollViewer.ScrollableHeight, targetOffset));
        scrollViewer.ScrollToVerticalOffset(targetOffset);
        e.Handled = true;
    }

    private void HideWorkDetails()
    {
        WorkDetailsPanel.DataContext = null;
        WorkDetailsPanel.Visibility = Visibility.Collapsed;
        WorkDetailsSynopsisText.Text = "";
        WorkDetailsOriginalSynopsisText.Text = "";
        WorkDetailsNoFilesText.Visibility = Visibility.Visible;
        WorkDetailsFilesList.Visibility = Visibility.Collapsed;
        WorkDialogSynopsisText.Text = "";
        WorkDialogOriginalSynopsisText.Text = "";
        WorkDialogNoFilesText.Visibility = Visibility.Visible;
        WorkDialogFilesList.Visibility = Visibility.Collapsed;
        WorkDialogRankingSummary.Visibility = Visibility.Collapsed;
        if (PersonDetailsDialog.Visibility != Visibility.Visible) CloseDetailOverlay();
    }

    private void RankingGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RankingGrid.SelectedItem is not RankingRow row)
        {
            HideRankingWorkDetails();
            return;
        }

        _selectedDetailsWork = row.Work;
        ShowWorkDetailsDialog(row.Work, row);
    }

    private void CloseRankingWorkDetails_Click(object sender, RoutedEventArgs e)
    {
        RankingGrid.SelectedItem = null;
        HideRankingWorkDetails();
    }

    private void HideRankingWorkDetails()
    {
        RankingWorkDetailsPanel.DataContext = null;
        RankingWorkDetailsPanel.Visibility = Visibility.Collapsed;
        RankingWorkSynopsisText.Text = "";
        RankingWorkOriginalSynopsisText.Text = "";
        RankingWorkNoFilesText.Visibility = Visibility.Visible;
        RankingWorkFilesList.Visibility = Visibility.Collapsed;
        if (PersonDetailsDialog.Visibility != Visibility.Visible) CloseDetailOverlay();
    }

    private async void PlayContextWork_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDetailsWork is not null) await PlayWorkAsync(_selectedDetailsWork);
    }

    private async void AddContextWork_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDetailsWork is not MediaWork work) return;
        await RunBusyAsync(async () =>
        {
            await _service.SetWatchlistAsync(work.Id, WatchState.Wanted, UiText.AddToWanted);
            CloseDetailOverlay();
            await RefreshAllAsync();
        });
    }

    private async void ToggleContextFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDetailsWork is not MediaWork work) return;
        await RunBusyAsync(async () =>
        {
            await _service.SetFavoriteAsync(work.Id, !work.IsFavorite);
            CloseDetailOverlay();
            await RefreshAllAsync();
        });
    }

    private async void AddSelectedWorkToWanted_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work) return;
        await _service.SetWatchlistAsync(work.Id, WatchState.Wanted, UiText.AddToWanted);
        HomeMessageText.Text = $"\u5DF2\u5C06\u300A{work.TitleZh}\u300B\u6DFB\u52A0\u5230\u60F3\u770B\u3002";
        await RefreshAllAsync();
    }

    private async void ToggleFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work) return;
        await _service.SetFavoriteAsync(work.Id, !work.IsFavorite);
        HomeMessageText.Text = !work.IsFavorite ? $"\u5DF2\u6536\u85CF\u300A{work.TitleZh}\u300B\u3002" : $"\u5DF2\u53D6\u6D88\u6536\u85CF\u300A{work.TitleZh}\u300B\u3002";
        await RefreshAllAsync();
    }

    private async void BindFile_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work) { HomeMessageText.Text = "\u8BF7\u5148\u9009\u62E9\u4F5C\u54C1\u3002"; return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "\u89C6\u9891\u6587\u4EF6|*.mp4;*.mkv;*.avi;*.mov;*.m4v;*.wmv;*.ts;*.m2ts;*.webm|\u6240\u6709\u6587\u4EF6|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        await RunBusyAsync(async () =>
        {
            var count = await _service.BindFilesAsync(work.Id, dialog.FileNames);
            HomeMessageText.Text = $"\u5DF2\u7ED1\u5B9A {count} \u4E2A\u6587\u4EF6\u5230\u300A{work.TitleZh}\u300B\u3002";
            await RefreshAllAsync();
        });
    }

    private async void UnbindFile_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work) return;
        var removed = await _service.UnbindFirstFileAsync(work.Id);
        HomeMessageText.Text = removed ? $"\u5DF2\u89E3\u9664\u300A{work.TitleZh}\u300B\u7684\u4E00\u4E2A\u6587\u4EF6\u7ED1\u5B9A\u3002" : "\u5F53\u524D\u4F5C\u54C1\u6CA1\u6709\u5DF2\u7ED1\u5B9A\u6587\u4EF6\u3002";
        await RefreshAllAsync();
    }

    private void MatchSelected_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is MediaWork work) HomeMessageText.Text = $"\u300A{work.TitleZh}\u300B\u652F\u6301\u6309 IMDb \u7F16\u53F7\u3001\u6807\u9898\u3001\u5E74\u4EFD\u548C SxxExx \u81EA\u52A8\u5339\u914D\u3002\u8BF7\u4F7F\u7528\u626B\u63CF\u672C\u5730\u5F00\u59CB\u5339\u914D\u3002";
    }

    private void ReviewMatch_Click(object sender, RoutedEventArgs e)
    {
        _ = ReviewPendingMatchesAsync();
    }

    private async Task ReviewPendingMatchesAsync()
    {
        if (_pendingMatchReviews.Count == 0)
        {
            System.Windows.MessageBox.Show("\u6682\u65E0\u5F85\u590D\u6838\u5339\u914D\u3002", UiText.ReviewMatch, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var bound = 0;
        foreach (var item in _pendingMatchReviews.ToList())
        {
            var workId = ShowMatchReviewDialog(item);
            if (workId is null) break;

            var count = 0;
            await RunBusyAsync(async () => count = await _service.BindFilesAsync(workId.Value, [item.FilePath]));
            if (count <= 0) continue;
            bound += count;
            _pendingMatchReviews = _pendingMatchReviews.Where(x => !x.FilePath.Equals(item.FilePath, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        await RefreshAllAsync();
        HomeMessageText.Text = bound == 0 ? "\u672A\u7ED1\u5B9A\u65B0\u6587\u4EF6\u3002" : $"\u5DF2\u590D\u6838\u5E76\u7ED1\u5B9A {bound} \u4E2A\u6587\u4EF6\uFF1B\u5269\u4F59 {_pendingMatchReviews.Count} \u9879\u5F85\u590D\u6838\u3002";
    }

    private Guid? ShowMatchReviewDialog(MatchReviewItem item)
    {
        var dialog = new Window
        {
            Title = UiText.ReviewMatch,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 720,
            Height = 560,
            MinWidth = 620,
            MinHeight = 460,
            ResizeMode = ResizeMode.CanResize,
            ShowInTaskbar = false,
            Background = (MediaBrush)FindResource("WindowBrush"),
            Foreground = (MediaBrush)FindResource("TextBrush"),
            FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI")
        };

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock { Text = UiText.ReviewMatch, FontSize = 22, FontWeight = FontWeights.SemiBold };
        Grid.SetRow(title, 0);
        root.Children.Add(title);

        var fileInfo = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        fileInfo.Children.Add(new TextBlock { Text = item.FileName, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var parsed = string.IsNullOrWhiteSpace(item.EpisodeText) ? "" : $"\u5206\u96C6\u6807\u8BB0\uFF1A{item.EpisodeText}  ";
        var imdb = string.IsNullOrWhiteSpace(item.ImdbId) ? "" : $"IMDb\uFF1A{item.ImdbId}  ";
        fileInfo.Children.Add(new TextBlock { Text = $"{parsed}{imdb}\u5E74\u4EFD\uFF1A{item.Year?.ToString() ?? UiText.NoData}", Foreground = (MediaBrush)FindResource("MutedBrush"), Margin = new Thickness(0, 4, 0, 0) });
        Grid.SetRow(fileInfo, 1);
        root.Children.Add(fileInfo);

        var candidateList = new System.Windows.Controls.ListBox
        {
            Margin = new Thickness(0, 16, 0, 0),
            ItemsSource = item.Candidates.Select(FormatMatchCandidate).ToList(),
            Style = (Style)FindResource("CardListStyle"),
            ItemContainerStyle = (Style)FindResource("CardListItemStyle")
        };
        candidateList.SelectedIndex = item.Candidates.Count == 0 ? -1 : 0;
        Grid.SetRow(candidateList, 2);
        root.Children.Add(candidateList);

        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
        var hint = new TextBlock { Text = "\u8BF7\u9009\u62E9\u5339\u914D\u5EA6\u6700\u9AD8\u4E14\u4E0E\u5E74\u4EFD\u76F8\u7B26\u7684\u4F5C\u54C1\uFF0C\u518D\u7ED1\u5B9A\u6587\u4EF6\u3002", Foreground = (MediaBrush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center };
        footer.Children.Add(hint);
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancel = new System.Windows.Controls.Button { Content = UiText.Cancel, Style = (Style)FindResource("SecondaryButton"), MinWidth = 76 };
        var bind = new System.Windows.Controls.Button { Content = UiText.BindFile, IsEnabled = item.Candidates.Count > 0, MinWidth = 100 };
        Guid? selectedWorkId = null;
        bind.Click += (_, _) =>
        {
            if (candidateList.SelectedIndex < 0 || candidateList.SelectedIndex >= item.Candidates.Count) return;
            selectedWorkId = item.Candidates[candidateList.SelectedIndex].WorkId;
            dialog.DialogResult = true;
        };
        cancel.Click += (_, _) => dialog.DialogResult = false;
        buttons.Children.Add(cancel);
        buttons.Children.Add(bind);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        dialog.Content = root;
        dialog.ShowDialog();
        return selectedWorkId;
    }

    private static string FormatMatchCandidate(MatchCandidate candidate)
    {
        var original = string.IsNullOrWhiteSpace(candidate.OriginalTitle) || candidate.OriginalTitle == candidate.TitleZh ? "" : $" / {candidate.OriginalTitle}";
        var year = candidate.Year?.ToString() ?? UiText.NoData;
        return $"{candidate.Score} \u5206  \u00B7  {candidate.TitleZh}{original}  \u00B7  {year}  \u00B7  {candidate.KindText}  \u00B7  {candidate.AvailabilityText}  \u00B7  {candidate.Source}";
    }

    private async void RefreshSelectedMetadata_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is not MediaWork work) return;
        await RunBusyAsync(async () =>
        {
            var refreshed = await _service.RefreshWorkAsync(work.Id);
            HomeMessageText.Text = refreshed is null ? "\u6CA1\u6709\u53EF\u7528\u7684\u5728\u7EBF\u8D44\u6599\u6E90\u6216\u5916\u90E8\u7F16\u53F7\u3002" : $"\u5DF2\u5237\u65B0\u300A{refreshed.TitleZh}\u300B\u8D44\u6599\u3002";
            await RefreshAllAsync();
        });
    }

    private async void RefreshDialogWorkMetadata_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDetailsWork is not MediaWork work) return;
        await RunBusyAsync(async () =>
        {
            var refreshed = await _service.RefreshWorkAsync(work.Id);
            await RefreshAllAsync();
            var latest = _allWorks.FirstOrDefault(x => x.Id == work.Id);
            if (latest is not null)
            {
                _selectedDetailsWork = latest;
                ShowWorkDetailsDialog(latest);
            }

            HomeMessageText.Text = refreshed is null
                ? "\u6CA1\u6709\u53EF\u7528\u7684\u5728\u7EBF\u8D44\u6599\u6E90\u6216\u5916\u90E8\u7F16\u53F7\uFF0C\u8BF7\u5148\u5728\u300C\u8BBE\u7F6E\u300D\u914D\u7F6ETMDb\u6216OMDb API key\u3002"
                : $"\u5DF2\u5237\u65B0\u300A{refreshed.TitleZh}\u300B\u8D44\u6599\uFF0C\u6D77\u62A5\u548C\u8BE6\u7EC6\u5B57\u6BB5\u5DF2\u4FDD\u5B58\u3002";
        });
    }

    private async void SaveDoubanSubject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDetailsWork is not MediaWork work) return;
        var subjectId = DoubanMetadataSource.NormalizeSubjectId(DoubanSubjectBox.Text);
        if (subjectId is null)
        {
            DoubanSubjectMessageText.Text = "\u8BF7\u8F93\u5165\u6709\u6548\u7684\u8C46\u74E3 subject ID \u6216\u4F5C\u54C1\u94FE\u63A5\u3002";
            return;
        }

        await RunBusyAsync(async () =>
        {
            var persistedId = await ResolvePersistedWorkIdAsync(work);
            var persisted = await _database.GetWorkAsync(persistedId) ?? work;
            persisted.ExternalIds["\u8C46\u74E3"] = subjectId;
            await _database.UpsertWorkAsync(persisted);

            var refreshed = await _service.RefreshWorkAsync(persisted.Id);
            await RefreshAllAsync();
            var latest = _allWorks.FirstOrDefault(x => x.Id == persisted.Id);
            if (latest is not null)
            {
                _selectedDetailsWork = latest;
                ShowWorkDetailsDialog(latest);
            }

            DoubanSubjectMessageText.Text = refreshed is null
                ? "\u5DF2\u4FDD\u5B58\u8C46\u74E3\u7F16\u53F7\uFF0C\u6682\u65F6\u6CA1\u6709\u83B7\u53D6\u5230\u8C46\u74E3\u8BE6\u7EC6\u8D44\u6599\uFF1B\u53EF\u7A0D\u540E\u70B9\u300C\u5237\u65B0\u8D44\u6599\u300D\u91CD\u8BD5\u3002"
                : $"\u5DF2\u4FDD\u5B58\u5E76\u8865\u5145\u300A{refreshed.TitleZh}\u300B\u7684\u8C46\u74E3\u6D77\u62A5\u548C\u8BE6\u7EC6\u8D44\u6599\u3002";
        });
    }

    private async void PlaySelected_Click(object sender, RoutedEventArgs e)
    {
        if (WorksGrid.SelectedItem is MediaWork work) await PlayWorkAsync(work);
    }

    private async void WorksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WorksGrid.SelectedItem is MediaWork work) await PlayWorkAsync(work);
    }

    private async Task PlayWorkAsync(MediaWork work)
    {
        var file = work.Files.FirstOrDefault(x => x.IsAvailable && File.Exists(x.FilePath)) ?? work.Files.FirstOrDefault(x => File.Exists(x.FilePath));
        if (file is null) { HomeMessageText.Text = $"\u300A{work.TitleZh}\u300B\u76EE\u524D\u6CA1\u6709\u53EF\u64AD\u653E\u7684\u672C\u5730\u6587\u4EF6\u3002"; return; }
        Process.Start(new ProcessStartInfo(file.FilePath) { UseShellExecute = true });
        await _service.RecordPlayAsync(work.Id, file.EpisodeId, false, 0);
        HomeMessageText.Text = $"\u5DF2\u64AD\u653E\u300A{work.TitleZh}\u300B\uFF0C\u672C\u673A\u64AD\u653E\u6B21\u6570\u5DF2\u8BB0\u5F55\u3002";
        await RefreshAllAsync();
    }

    private async void ScanLocal_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog { Description = "\u9009\u62E9\u8981\u626B\u63CF\u7684\u5F71\u89C6\u76EE\u5F55" };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        await RunBusyAsync(async () =>
        {
            var result = await _service.ScanFolderAsync(dialog.SelectedPath);
            _lastScanMessages = result.Messages;
            _pendingMatchReviews = result.PendingMatches ?? [];
            await RefreshAllAsync();
            HomeMessageText.Text = $"\u626B\u63CF\u5B8C\u6210\uFF1A\u53D1\u73B0 {result.FilesFound} \u4E2A\u89C6\u9891\uFF0C\u7ED1\u5B9A {result.BoundFiles} \u4E2A\uFF0C\u65B0\u5EFA {result.NewWorks} \u9879\uFF0C\u5F85\u590D\u6838 {result.ReviewItems} \u9879\u3002";
        });
    }

    private async void RefreshRankings_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(RefreshRankingsAsync);
    private async void RankingFilterChanged(object sender, SelectionChangedEventArgs e) { if (_loaded) await RefreshRankingsAsync(); }

    private async Task RefreshRankingsAsync()
    {
        if (RankingMetricCombo.SelectedItem is not RankingOption option) return;
        var kindText = (RankingKindCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var availabilityText = (RankingAvailabilityCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var source = (RankingSourceCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var market = (RankingMarketCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var period = (RankingPeriodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var filter = new RankingFilter(
            Kind: kindText == UiText.Movie ? MediaKind.Movie : kindText == UiText.Series ? MediaKind.Series : null,
            Country: NullIfAll(RankingCountryBox.Text),
            Genre: NullIfAll(RankingGenreBox.Text),
            Year: int.TryParse(RankingYearBox.Text, out var year) ? year : null,
            Availability: availabilityText switch { UiText.NoLocalFile => LocalAvailability.None, UiText.PartialLocal => LocalAvailability.Partial, UiText.CompleteLocal => LocalAvailability.Complete, UiText.MissingFile => LocalAvailability.Missing, _ => null },
            CapturedAfter: period switch { UiText.Last30Days => DateTime.UtcNow.AddDays(-30), UiText.LastYear => DateTime.UtcNow.AddYears(-1), _ => null },
            Source: source == UiText.AllSources ? null : source,
            Market: market == UiText.AllMarkets ? null : market);
        var rows = await _service.GetRankingAsync(option.Metric, filter);
        RankingGrid.ItemsSource = rows;
        RankingMessageText.Text = rows.Count == 0 ? "\u6682\u65E0\u6570\u636E\uFF1A\u7535\u89C6\u5267\u6CA1\u6709\u7968\u623F\u65F6\u4E0D\u4F1A\u5957\u7528\u7535\u5F71\u7968\u623F\u89C4\u5219\uFF1B\u8BF7\u68C0\u67E5\u6765\u6E90\u3001\u5E02\u573A\u6216\u65F6\u95F4\u7B5B\u9009\u3002" : $"\u5171 {rows.Count} \u9879\u3002\u6BCF\u4E00\u884C\u90FD\u4FDD\u7559\u6765\u6E90\u3001\u5E02\u573A\u548C\u91C7\u96C6\u65F6\u95F4\u3002";
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e) => await RunBusyAsync(async () =>
    {
        _settings = new MetadataSettings { TmdbApiKey = NullIfEmpty(TmdbKeyBox.Password), OmdbApiKey = NullIfEmpty(OmdbKeyBox.Password), KobisApiKey = NullIfEmpty(KobisKeyBox.Password) };
        await _settingsStore.SaveAsync(_settings);
        _service = BuildService(_settings);
        await _service.InitializeAsync();
        SourcesList.ItemsSource = _service.DescribeSources(_settings);
        SettingsMessageText.Text = "\u5DF2\u4FDD\u5B58\u3002API key \u5DF2\u4F7F\u7528\u5F53\u524D Windows \u7528\u6237 DPAPI \u52A0\u5BC6\u5B58\u50A8\u3002";
    });

    private void CancelSettings_Click(object sender, RoutedEventArgs e) => LoadSettingsIntoFields();

    private async void RetrySources_Click(object sender, RoutedEventArgs e)
    {
        _settings = await _settingsStore.LoadAsync();
        LoadSettingsIntoFields();
        SourcesList.ItemsSource = _service.DescribeSources(_settings);
        SettingsMessageText.Text = "\u5DF2\u91CD\u65B0\u8BFB\u53D6\u672C\u5730\u8BBE\u7F6E\u3002";
    }

    private void LoadSettingsIntoFields()
    {
        TmdbKeyBox.Password = _settings.TmdbApiKey ?? "";
        OmdbKeyBox.Password = _settings.OmdbApiKey ?? "";
        KobisKeyBox.Password = _settings.KobisApiKey ?? "";
    }

    private async Task<Guid> ResolvePersistedWorkIdAsync(MediaWork work)
    {
        foreach (var id in work.ExternalIds)
        {
            var existing = await _database.FindWorkByExternalIdAsync(id.Key, id.Value);
            if (existing is not null) return existing.Id;
        }
        return work.Id;
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        try
        {
            IsEnabled = false;
            await action();
        }
        catch (Exception ex) { ShowError("\u64CD\u4F5C\u5931\u8D25", ex); }
        finally { IsEnabled = true; }
    }

    private static void ShowError(string title, Exception ex)
    {
        App.LogError(ex);
        System.Windows.MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private CatalogService BuildService(MetadataSettings settings) => new(_database,
        [new TmdbMetadataSource(settings.TmdbApiKey), new OmdbMetadataSource(settings.OmdbApiKey), new DoubanMetadataSource(), new TvMazeMetadataSource(), new BangumiMetadataSource()]);

    private static string WorkKey(MediaWork work)
    {
        var external = work.ExternalIds.OrderBy(x => x.Key).FirstOrDefault();
        return external.Key is null ? $"{work.Kind}|{work.OriginalTitle}|{work.TitleZh}|{work.Year}" : $"{external.Key}|{external.Value}";
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? NullIfAll(string? value) => string.IsNullOrWhiteSpace(value) || value == "\u5168\u90E8" ? null : value.Trim();
    private static string ResolveDataRoot() => Path.Combine(@"D:\", "CinemaAtlas", "Data");

    public sealed record RoleOption(string DisplayName, CreditRole? Role) { public override string ToString() => DisplayName; }

    public sealed class ImportCreditRow
    {
        public ImportCreditRow(Person person, MediaWork work, IReadOnlyList<PersonCredit> credits, string roleText) { Person = person; Work = work; Credits = credits; RoleText = roleText; }
        public Person Person { get; }
        public MediaWork Work { get; }
        public IReadOnlyList<PersonCredit> Credits { get; }
        public string RoleText { get; }
        public string KindText => Work.KindText;
        public bool IsSelected { get; set; }
    }

    public sealed record RankingOption(string DisplayName, MetricKind Metric) { public override string ToString() => DisplayName; }
}
