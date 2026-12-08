using System.Windows;
using Elcano.Core;

namespace Elcano.App;

public sealed partial class MainViewModel
{
    private sealed record TransferSelection(ConnectionProfile Profile, string Bucket, ObjectEntry[] Entries, bool Move);
    private TransferSelection? transferClipboard;
    private ObjectEntry[] explorerSelection = [];
    private readonly ObjectTransferService objectTransfers = new();
    public ActionCommand CopyObjectsCommand { get; private set; } = null!;
    public ActionCommand CutObjectsCommand { get; private set; } = null!;
    public ActionCommand PasteObjectsCommand { get; private set; } = null!;
    public ActionCommand CopyToCommand { get; private set; } = null!;
    public ActionCommand MoveToCommand { get; private set; } = null!;
    public ActionCommand ClearTransferClipboardCommand { get; private set; } = null!;
    public ActionCommand ChooseClipboardDestinationCommand { get; private set; } = null!;
    public bool HasTransferClipboard => transferClipboard is not null;
    public string TransferClipboardLabel => transferClipboard is { } value
        ? $"{(value.Move ? "Mover" : "Copiar")}: {(value.Entries.Length == 1 ? value.Entries[0].Name : $"{value.Entries.Length} elementos")}" : "";
    public string TransferClipboardDetails => transferClipboard is { } value
        ? $"{TransferClipboardLabel}\nOrigen: s3://{value.Bucket}/\nNavega al destino y pulsa Pegar aquí o Ctrl+V. «…» permite elegir otra ruta y reemplazar archivos." : "";
    private ObjectEntry[] TransferEntries => explorerSelection.Where(Entries.Contains).ToArray() is { Length: > 0 } selected
        ? selected : SelectedEntry is { } entry && Entries.Contains(entry) ? [entry] : [];
    public void SetExplorerSelection(IEnumerable<ObjectEntry> selection) { explorerSelection = selection.ToArray(); RefreshCommands(); }
    private bool CanTransferSelection() => CanBrowse() && TransferEntries.Length > 0;
    private bool CanPasteObjects() => CanBrowse() && transferClipboard is { } value && value.Profile == SelectedProfile;
    private void InitializeTransferCommands()
    {
        CopyObjectsCommand = Command(() => RememberTransfer(false), CanTransferSelection);
        CutObjectsCommand = Command(() => RememberTransfer(true), CanTransferSelection);
        PasteObjectsCommand = Command(() => { if (transferClipboard is { } value) _ = TransferObjectsAsync(value, new(SelectedBucket!, prefix, false)); }, CanPasteObjects);
        CopyToCommand = Command(() => ChooseTransferDestination(CaptureSelection(false)), CanTransferSelection);
        MoveToCommand = Command(() => ChooseTransferDestination(CaptureSelection(true)), CanTransferSelection);
        ClearTransferClipboardCommand = Command(ClearTransferClipboard, () => IsIdle && HasTransferClipboard);
        ChooseClipboardDestinationCommand = Command(() => { if (transferClipboard is { } value) ChooseTransferDestination(value); }, CanPasteObjects);
    }
    private TransferSelection CaptureSelection(bool move) => new(SelectedProfile!, SelectedBucket!, TransferEntries, move);
    private void RememberTransfer(bool move)
    {
        transferClipboard = CaptureSelection(move);
        NotifyTransferClipboard();
        Status = $"{TransferClipboardLabel}. Navega a la carpeta de destino y pulsa Ctrl+V. No se ha cambiado ningún archivo.";
    }
    private void ClearTransferClipboard() { transferClipboard = null; NotifyTransferClipboard(); }
    private void NotifyTransferClipboard()
    {
        Notify(nameof(HasTransferClipboard)); Notify(nameof(TransferClipboardLabel)); Notify(nameof(TransferClipboardDetails)); RefreshCommands();
    }
    private void ChooseTransferDestination(TransferSelection selection)
    {
        var dialog = new TransferDestinationDialog(s3, selection.Profile, Buckets.ToArray(), selection.Bucket, prefix, selection.Entries, selection.Move, SelectedBucket)
        { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true && dialog.Result is { } destination) _ = TransferObjectsAsync(selection, destination);
    }
    private Task TransferObjectsAsync(TransferSelection selection, TransferDestination destination) => RunAsync("Preparando la transferencia…", async token =>
    {
        var reporter = new Progress<ObjectTransferProgress>(value =>
        {
            Progress = !selection.Move ? value.Percent : value.Phase == "Retirando originales" ? 90 + value.Percent / 10 : value.Percent * .9;
            Status = value.Total == 0 ? $"Revisando {value.Completed:N0} objetos · {ObjectEntry.FormatSize(value.Bytes)}."
                : $"{value.Phase}: {value.Completed:N0} de {value.Total:N0} objetos · {ObjectEntry.FormatSize(value.Bytes)} / {ObjectEntry.FormatSize(value.TotalBytes)}.";
        });
        using var plan = await objectTransfers.PrepareAsync(selection.Profile, selection.Bucket, selection.Entries, destination.Bucket, destination.Prefix, destination.Replace, reporter, token);
        token.ThrowIfCancellationRequested();
        var sourceNames = string.Join("\n", selection.Entries.Take(5).Select(entry => $"s3://{selection.Bucket}/{entry.Key}"));
        if (selection.Entries.Length > 5) sourceNames += $"\n… y {selection.Entries.Length - 5} elementos más";
        var operationName = selection.Move ? "Mover" : "Copiar";
        var message = $"{operationName} {plan.Files:N0} archivos y sus carpetas · {ObjectEntry.FormatSize(plan.Bytes)}\n\nConexión: {selection.Profile.Name}\nOrigen:\n{sourceNames}\n\nCarpeta de destino: s3://{destination.Bucket}/{destination.Prefix}\nLos elementos conservarán su nombre y estructura.";
        if (plan.Replacements > 0) message += $"\n\nSe reemplazarán {plan.Replacements:N0} objetos existentes.";
        if (selection.Move) message += "\n\nPrimero se verificarán las copias y después se retirarán los originales. Mover no es atómico: evita cambios desde otros clientes. Si cancelas durante la eliminación, lo ya retirado no se restaura.";
        if (MessageBox.Show(Application.Current.MainWindow, message, operationName + " elementos", MessageBoxButton.YesNo,
            selection.Move || plan.Replacements > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        { Status = "Transferencia cancelada. No se cambió ningún archivo."; return; }
        token.ThrowIfCancellationRequested();
        InvalidateCache(); CancelFolderCount();
        if (selection.Move) ClearTransferClipboard();
        if (previewTarget is { Profile: { } openedProfile } opened && openedProfile.Id == selection.Profile.Id && selection.Entries.Any(entry =>
            selection.Move && opened.Bucket == selection.Bucket && (entry.IsFolder ? opened.Key.StartsWith(entry.Key, StringComparison.Ordinal) : opened.Key == entry.Key)
            || opened.Bucket == destination.Bucket && (entry.IsFolder ? opened.Key.StartsWith(destination.Prefix + entry.Key[..^1].Split('/')[^1] + "/", StringComparison.Ordinal)
                : opened.Key == destination.Prefix + entry.Key.Split('/')[^1]))) ClearPreview();
        try
        {
            var result = await objectTransfers.ExecuteAsync(selection.Profile, plan, selection.Move, reporter, token);
            Status = selection.Move ? $"Movimiento terminado: {result.Moved:N0} objetos trasladados a s3://{destination.Bucket}/{destination.Prefix}."
                : $"Copia terminada: {result.Copied:N0} objetos en s3://{destination.Bucket}/{destination.Prefix}.";
        }
        finally
        {
            InvalidateCache();
            if (SelectedBucket is { } visibleBucket) await RefreshAfterFolderChangeAsync(selection.Profile, visibleBucket);
        }
    });
}
