using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Elcano.Core;

namespace Elcano.App;

public sealed record TransferDestination(string Bucket, string Prefix, bool Replace);
public partial class TransferDestinationDialog : Window
{
    private readonly IS3Service storage;
    private readonly ConnectionProfile profile;
    private readonly string sourceBucket;
    private readonly IReadOnlyList<ObjectEntry> selection;
    private readonly ObservableCollection<ObjectEntry> folders = [];
    private CancellationTokenSource? loading;
    private string currentPrefix = "";
    private string? continuation;
    private bool ready, busy, closed;
    public TransferDestination? Result { get; private set; }
    public TransferDestinationDialog(IS3Service storage, ConnectionProfile profile, IReadOnlyList<string> buckets, string sourceBucket,
        string initialPrefix, IReadOnlyList<ObjectEntry> selection, bool move, string? initialBucket = null)
    {
        this.storage = storage; this.profile = profile; this.sourceBucket = sourceBucket; this.selection = selection;
        InitializeComponent(); ThemeManager.Attach(this);
        Title = move ? "Mover a otra carpeta" : "Copiar a otra carpeta"; Heading.Text = Title;
        SourceLabel.Text = $"{selection.Count:N0} {(selection.Count == 1 ? "elemento" : "elementos")} · Conexión: {profile.Name}";
        MoveNotice.Visibility = move ? Visibility.Visible : Visibility.Collapsed;
        Folders.ItemsSource = folders;
        BucketInput.ItemsSource = buckets; BucketInput.SelectedItem = initialBucket ?? sourceBucket;
        PathInput.Text = initialPrefix;
        ready = true;
        Loaded += async (_, _) => await LoadAsync(initialPrefix);
        Closed += (_, _) => { closed = true; loading?.Cancel(); };
    }
    private void SetBusy(bool value)
    {
        busy = value; Navigation.IsEnabled = !value; UpButton.IsEnabled = !value && currentPrefix.Length > 0;
        GoButton.IsEnabled = !value; Folders.IsEnabled = !value; MoreButton.IsEnabled = !value;
        LoadingBar.Visibility = value ? Visibility.Visible : Visibility.Hidden;
        UpdateDestination();
    }
    private void UpdateDestination()
    {
        if (!ready) return;
        var bucket = BucketInput.SelectedItem as string;
        var prefix = ObjectTransferService.NormalizePrefix(PathInput.Text);
        var target = selection.Count == 1 ? prefix + (selection[0].IsFolder ? selection[0].Key[..^1].Split('/')[^1] + "/" : selection[0].Key.Split('/')[^1]) : prefix;
        DestinationPath.Text = bucket is null ? "" : $"Destino: s3://{bucket}/{target}";
        DestinationPath.ToolTip = DestinationPath.Text;
        try
        {
            ObjectTransferService.ValidateDestination(sourceBucket, selection, bucket ?? "", prefix);
            AcceptButton.IsEnabled = !busy; ErrorLabel.Text = "";
        }
        catch (ArgumentException exception) { AcceptButton.IsEnabled = false; ErrorLabel.Text = exception.Message; }
    }
    private async Task LoadAsync(string prefix, bool more = false)
    {
        if (BucketInput.SelectedItem is not string bucket || closed) return;
        loading?.Cancel();
        using var cancellation = new CancellationTokenSource(); loading = cancellation;
        SetBusy(true); LoadStatus.Text = "Cargando carpetas…"; ErrorLabel.Text = "";
        try
        {
            if (!more) { currentPrefix = prefix; continuation = null; folders.Clear(); PathInput.Text = prefix; }
            var previous = continuation;
            var page = await storage.ListAsync(profile, bucket, currentPrefix, more ? previous : null, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (page.NextToken is not null && page.NextToken == previous) throw new InvalidOperationException("Token de paginación repetido.");
            foreach (var folder in page.Entries.Where(entry => entry.IsFolder)) if (!folders.Any(item => item.Key == folder.Key)) folders.Add(folder);
            continuation = page.NextToken;
            LoadStatus.Text = $"{folders.Count:N0} carpetas · {(currentPrefix.Length == 0 ? "Raíz del bucket" : currentPrefix)}";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        { if (!closed) { LoadStatus.Text = "No se pudo listar esta carpeta. Puedes escribir el destino o volver a intentarlo."; } }
        finally
        {
            if (loading == cancellation && !closed)
            {
                loading = null; SetBusy(false); MoreButton.Visibility = continuation is null ? Visibility.Collapsed : Visibility.Visible;
                EmptyLabel.Visibility = folders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
    private async void BucketChanged(object sender, SelectionChangedEventArgs e) { if (ready) await LoadAsync(""); }
    private void PathChanged(object sender, TextChangedEventArgs e) => UpdateDestination();
    private async void GoToPath(object sender, RoutedEventArgs e) => await LoadAsync(ObjectTransferService.NormalizePrefix(PathInput.Text));
    private async void PathKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && !busy) { e.Handled = true; await LoadAsync(ObjectTransferService.NormalizePrefix(PathInput.Text)); } }
    private async void GoUp(object sender, RoutedEventArgs e)
    {
        var trimmed = currentPrefix.TrimEnd('/'); var slash = trimmed.LastIndexOf('/');
        await LoadAsync(slash < 0 ? "" : trimmed[..(slash + 1)]);
    }
    private async void OpenFolder(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Folders, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: ObjectEntry entry } && !busy) await LoadAsync(entry.Key);
    }
    private async void FolderKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && Folders.SelectedItem is ObjectEntry entry && !busy) { e.Handled = true; await LoadAsync(entry.Key); } }
    private async void LoadMore(object sender, RoutedEventArgs e) => await LoadAsync(currentPrefix, true);
    private void Accept(object sender, RoutedEventArgs e)
    {
        UpdateDestination(); if (!AcceptButton.IsEnabled || BucketInput.SelectedItem is not string bucket) return;
        Result = new(bucket, ObjectTransferService.NormalizePrefix(PathInput.Text), ReplaceInput.IsChecked == true);
        DialogResult = true;
    }
}
