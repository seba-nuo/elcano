using System.ComponentModel;
using System.Data;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DuckDB.NET.Data;
using Elcano.App;
using Elcano.Core;

namespace Elcano.UiTests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var output = Path.GetFullPath(args.FirstOrDefault() ?? "TestResults/UI"); Directory.CreateDirectory(output);
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Elcano;component/Themes/Controls.xaml", UriKind.Relative) });
        ThemeManager.Apply(true);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var storage = new FakeStorage(); storage.Objects["a/sub/archivo.txt"] = [1]; storage.Objects["b/archivo.txt"] = [1]; storage.Objects["denegado/x.txt"] = [1];
        for (var i = 0; i < 450; i++) storage.Objects[$"pages/{i:D4}.txt"] = [1];
        var vm = new MainViewModel(storage, new ProfileStore(output), new ClientPreferencesStore(output), new DiagnosticLog(Path.Combine(output, "logs")));
        vm.PrefetchEnabled = false;
        var window = new MainWindow(vm) { Left = -16000, Top = -16000, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show(); Pump(window);
        try
        {
            Check(window.Title == "Elcano" && typeof(MainWindow).Assembly.GetName().Name == "Elcano", "La ventana y el ejecutable usan el nombre Elcano");
            var file = Path.Combine(output, "ui.parquet");
            using (var db = new DuckDBConnection("Data Source=:memory:"))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = $"COPY (SELECT i AS importe, i AS \"total-ventas\", NULL::VARCHAR AS nulo, '' AS vacio FROM (VALUES (10),(2),(100)) t(i)) TO {ParquetService.Literal(file.Replace('\\', '/'))} (FORMAT PARQUET);"; command.ExecuteNonQuery();
            }
            Wait(vm.OpenLocalAsync(file)); Pump(window);
            var grid = (DataGrid)window.FindName("PreviewGrid");
            Check(grid.Columns.Select(column => column.Header?.ToString()).SequenceEqual(new[] { "importe", "total-ventas", "nulo", "vacio" }), "La tabla conserva las columnas dinámicas del Parquet");
            typeof(DataGrid).GetMethod("PerformSort", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(grid, [grid.Columns[0]]); Pump(window);
            Check(grid.Items.Cast<DataRowView>().Select(row => row[0].ToString()).SequenceEqual(new[] { "2", "10", "100" }), "La tabla ordena números según su tipo");
            Check(grid.Columns[0].SortDirection == ListSortDirection.Ascending, "La cabecera refleja la dirección de orden");
            var editor = (SqlEditor)window.FindName("QueryEditor"); var list = (ListBox)window.FindName("CompletionList");
            editor.Text = "SELECT \"total-ventas\" FROM archivo"; editor.CaretIndex = 21;
            var suggestion = new SqlSuggestion("total-ventas", "\"total-ventas\"", "BIGINT"); list.ItemsSource = new[] { suggestion }; list.SelectedItem = suggestion;
            typeof(MainWindow).GetMethod("InsertCompletion", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
            Check(editor.Text == "SELECT \"total-ventas\" FROM archivo", "Autocompletar no duplica el identificador entre comillas");
            vm.QueryText = ParquetQuery.Default; Pump(window);
            Check(Descendants(grid).OfType<TextBlock>().Any(text => text.Text == "NULL" && text.FontStyle == FontStyles.Italic), "NULL tiene representación distinta del texto vacío");
            grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[0]); grid.Focus();
            Check(grid.BeginEdit(), "Una celda permite seleccionar texto bajo demanda"); Pump(window);
            var cellEditor = Descendants(grid).OfType<TextBox>().Single(); var originalValue = ((DataRowView)grid.Items[0])[0].ToString();
            cellEditor.SelectAll();
            Check(cellEditor.IsReadOnly && cellEditor.SelectedText == originalValue, "El editor bajo demanda permite seleccionar el valor sin modificarlo");
            grid.Columns[0].OnPastingCellClipboardContent(grid.Items[0], "cambiado");
            Check(((DataRowView)grid.Items[0])[0].ToString() == originalValue, "Pegar sobre una celda no modifica los datos de la vista");
            grid.CommitEdit(DataGridEditingUnit.Cell, true); grid.CommitEdit(DataGridEditingUnit.Row, true); Pump(window);
            foreach (var dark in new[] { true, false })
            {
                ThemeManager.Apply(dark); window.Width = 1080; window.Height = 680; Pump(window);
                var headers = Descendants(grid).OfType<DataGridColumnHeader>().Where(header => header.Column is not null).SelectMany(Descendants).OfType<TextBlock>().Select(text => text.Text).ToArray();
                Check(headers.Contains("total-ventas"), "El nombre de la columna se conserva en ambos temas");
                Save(window, Path.Combine(output, dark ? "dark.png" : "light.png"));
            }
            var schema = new DataTable(); schema.Columns.Add("Columna"); schema.Columns.Add("Tipo");
            for (var i = 0; i < 70; i++) schema.Rows.Add("col_" + i, "BIGINT");
            var picker = new ColumnsDialog(schema, ["col_69"]) { Owner = window, Left = -16000, Top = -16000, WindowStartupLocation = WindowStartupLocation.Manual };
            app.Dispatcher.BeginInvoke(() => { Check(picker.SelectedColumns.SequenceEqual(new[] { "col_69" }), "Selector permite elegir columnas posteriores a la 64"); picker.DialogResult = true; });
            Check(picker.ShowDialog() == true, "Selector confirma la elección de columnas");
            BenchmarkPreviewScroll(window, vm, output);
            vm.SelectedProfile = new ConnectionProfile { Name = "Pruebas", Endpoint = "http://localhost:9000", AccessKey = "test", SecretKey = "test-secret" };
            vm.ConnectCommand.Execute(null); Wait(Idle(vm));
            CheckTransferInterface(app, window, vm, storage, output);
            vm.Filter = "pages"; vm.SelectedEntry = vm.Entries.Single(); vm.OpenSelected(); Wait(Idle(vm));
            Check(vm.Filter == "" && vm.Entries.Count == 200, "Una carpeta nueva no hereda un filtro que oculte sus archivos");
            vm.NextPageCommand.Execute(null); Wait(Idle(vm)); vm.SelectedEntry = vm.Entries[10]; var selected = vm.SelectedEntry.Key; vm.RememberExplorerScroll(10);
            vm.UpCommand.Execute(null); Wait(Idle(vm));
            Check(vm.Filter == "pages" && vm.SelectedEntry?.Key == "pages/", "Volver conserva filtro y selección del padre");
            vm.OpenSelected(); Wait(Idle(vm));
            Check(vm.PageLabel == "Página 2 de 3" && vm.SelectedEntry?.Key == selected && vm.ExplorerScrollOffset == 10, "Volver conserva página, selección y posición del explorador");
            vm.Filter = "sin-resultados"; Check(vm.Entries.Count == 0 && vm.ExplorerEmptyMessage.Contains("Sin coincidencias"), "El estado vacío distingue un filtro sin resultados"); vm.ClearFilterCommand.Execute(null);
            Check(vm.Entries.Count == 200, "El filtro se puede limpiar con una acción");
            Check(vm.ExplorerCacheLabel.StartsWith("Caché"), "Se identifica un listado recuperado de memoria");
            vm.UpCommand.Execute(null); Wait(Idle(vm)); vm.Filter = "";
            var before = storage.Calls.GetValueOrDefault("b/"); Wait(Task.Delay(2200));
            Check(storage.Calls.GetValueOrDefault("b/") == before, "Desactivar la precarga evita peticiones especulativas");
            vm.PrefetchEnabled = true; Wait(Until(() => storage.Calls.GetValueOrDefault("b/") > before)); vm.PrefetchEnabled = false;
            Check(!new ClientPreferencesStore(output).Load().PrefetchEnabled, "La preferencia se guarda al cambiarla");
            vm.SelectedEntry = vm.Entries.Single(entry => entry.Key == "denegado/"); vm.OpenSelected(); Wait(Idle(vm));
            Check(vm.HasError && vm.DiagnosticDetails.Length > 0 && !vm.DiagnosticDetails.Contains("test-secret") && !vm.DiagnosticDetails.Contains("SELECT"), "Los errores ofrecen un diagnóstico sin secretos ni consultas");
            Console.WriteLine("Pruebas WPF completas. Capturas: " + output); return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
        finally { vm.StopBackgroundWork(); window.Close(); app.Shutdown(); }
    }
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    private static void BenchmarkPreviewScroll(MainWindow window, MainViewModel vm, string output)
    {
        var file = Path.Combine(output, "scroll-wide.parquet");
        using (var db = new DuckDBConnection("Data Source=:memory:"))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = $"COPY (SELECT {string.Join(",", Enumerable.Range(0, 64).Select(index => $"repeat('campo-{index}-', 60) AS \"col-{index}\""))} FROM range(200)) TO {ParquetService.Literal(file.Replace('\\', '/'))} (FORMAT PARQUET)";
            command.ExecuteNonQuery();
        }
        Wait(vm.OpenLocalAsync(file)); vm.QueryText = "SELECT * FROM archivo"; vm.ExecuteQueryCommand.Execute(null); Wait(Idle(vm)); Pump(window);
        var grid = (DataGrid)window.FindName("PreviewGrid");
        var viewer = Descendants(grid).OfType<ScrollViewer>().First();
        var clock = System.Diagnostics.Stopwatch.StartNew(); var maxCells = 0; var maxEditors = 0;
        for (var index = 0; index < 24; index++)
        {
            viewer.ScrollToHorizontalOffset(viewer.ScrollableWidth * (index % 4) / 3); Pump(window);
            maxCells = Math.Max(maxCells, Descendants(grid).OfType<DataGridCell>().Count());
            maxEditors = Math.Max(maxEditors, Descendants(grid).OfType<TextBox>().Count());
        }
        clock.Stop();
        Check(grid.Columns.Count == 64 && maxEditors == 0 && maxCells < 500, "El scroll de 64 columnas mantiene celdas virtualizadas sin editores de texto permanentes");
        var report = $"horizontal_scroll_24_steps_ms={clock.ElapsedMilliseconds}; max_realized_cells={maxCells}; max_text_editors={maxEditors}";
        File.WriteAllText(Path.Combine(output, "scroll-performance.txt"), report); Console.WriteLine(report);
    }
    private static void CheckTransferInterface(Application app, MainWindow window, MainViewModel vm, FakeStorage storage, string output)
    {
        var explorer = (ListBox)window.FindName("ObjectGrid");
        explorer.SelectedItems.Clear(); explorer.SelectedItems.Add(vm.Entries.Single(entry => entry.Key == "a/")); explorer.SelectedItems.Add(vm.Entries.Single(entry => entry.Key == "b/"));
        vm.CopyObjectsCommand.Execute(null); Pump(window);
        Check(vm.HasTransferClipboard && vm.TransferClipboardLabel.Contains("2 elementos") && vm.PasteObjectsCommand.CanExecute(null), "La selección múltiple prepara una copia sin cambiar archivos");
        Check(!vm.DeleteCommand.CanExecute(null) && !vm.DownloadCommand.CanExecute(null), "Las acciones de un solo archivo no actúan sobre una selección múltiple");
        ThemeManager.Apply(true); Pump(window); Save(window, Path.Combine(output, "transfer-clipboard-dark.png"));
        vm.SelectedBucket = "otro"; Wait(Idle(vm));
        Check(vm.HasTransferClipboard && vm.PasteObjectsCommand.CanExecute(null), "La selección para pegar se conserva al cambiar de bucket");
        vm.ClearTransferClipboardCommand.Execute(null);
        Check(!vm.HasTransferClipboard && !vm.PasteObjectsCommand.CanExecute(null), "Cancelar la selección desactiva pegar");
        vm.SelectedBucket = "demo"; Wait(Idle(vm));
        var selected = vm.Entries.Single(entry => entry.Key == "a/"); explorer.SelectedItems.Clear(); explorer.SelectedItems.Add(selected);
        vm.CutObjectsCommand.Execute(null);
        Check(vm.TransferClipboardLabel.StartsWith("Mover:") && storage.Objects.ContainsKey("a/sub/archivo.txt"), "Cortar solo prepara el movimiento y conserva los originales");
        var profile = vm.SelectedProfile!;
        vm.SelectedProfile = profile with { Id = Guid.NewGuid(), Name = "Otra conexión" };
        Check(!vm.HasTransferClipboard && !vm.PasteObjectsCommand.CanExecute(null), "Cambiar de conexión limpia el portapapeles interno");
        vm.SelectedProfile = profile; vm.ConnectCommand.Execute(null); Wait(Idle(vm));

        var pickerStorage = new FakeStorage();
        for (var i = 0; i < 450; i++) pickerStorage.Objects[$"carpeta-{i:D3}/archivo.txt"] = [1];
        var picker = new TransferDestinationDialog(pickerStorage, profile, ["demo", "otro"], "demo", "", [selected], true)
        { Owner = window, Left = -16000, Top = -16000, WindowStartupLocation = WindowStartupLocation.Manual };
        app.Dispatcher.BeginInvoke(() =>
        {
            var folders = (ListBox)picker.FindName("Folders"); var more = (Button)picker.FindName("MoreButton");
            Check(folders.Items.Count == 200 && more.Visibility == Visibility.Visible, "El selector de destino pagina las carpetas");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(folders.Items.Count == 400, "El selector carga más carpetas sin perder las anteriores");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(folders.Items.Count == 450 && more.Visibility == Visibility.Collapsed, "El selector termina la paginación sin peticiones repetidas");
            ((ComboBox)picker.FindName("BucketInput")).SelectedItem = "otro";
            ((TextBox)picker.FindName("PathInput")).Text = "destino/nuevo";
            ((CheckBox)picker.FindName("ReplaceInput")).IsChecked = true;
            Check(((Button)picker.FindName("AcceptButton")).IsEnabled, "El selector admite otro bucket y una carpeta virtual nueva");
            foreach (var dark in new[] { true, false })
            { ThemeManager.Apply(dark); Pump(picker); Save(picker, Path.Combine(output, dark ? "transfer-destination-dark.png" : "transfer-destination-light.png")); }
            ((Button)picker.FindName("AcceptButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, DispatcherPriority.ContextIdle);
        Check(picker.ShowDialog() == true && picker.Result == new TransferDestination("otro", "destino/nuevo/", true), "El selector confirma destino normalizado y política de reemplazo explícita");
        ThemeManager.Apply(false);
    }
    private static void Pump(Window window) { window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); window.UpdateLayout(); }
    private static void Wait(Task task)
    { if (!task.IsCompleted) { var frame = new DispatcherFrame(); _ = task.ContinueWith(_ => Application.Current.Dispatcher.BeginInvoke(() => frame.Continue = false)); Dispatcher.PushFrame(frame); } task.GetAwaiter().GetResult(); }
    private static async Task Idle(MainViewModel vm) => await Until(() => vm.IsIdle);
    private static async Task Until(Func<bool> condition) { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)); while (!condition()) await Task.Delay(10, timeout.Token); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) { var child = VisualTreeHelper.GetChild(parent, i); yield return child; foreach (var nested in Descendants(child)) yield return nested; } }
    private static void Save(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var width = (int)Math.Ceiling(content.ActualWidth + content.Margin.Left + content.Margin.Right);
        var height = (int)Math.Ceiling(content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var drawing = background.RenderOpen()) drawing.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        bitmap.Render(background); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }
}
