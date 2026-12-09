using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.Globalization;

namespace Elcano.App;

public sealed class SelectableTextColumn : DataGridColumn
{
    private BindingBase? binding;
    public BindingBase? Binding
    {
        get => binding;
        set { binding = value; ClipboardContentBinding = value; displayBinding = null; displayStyle = selectionStyle = null; }
    }
    private Binding? displayBinding;
    private Style? displayStyle, selectionStyle;
    private void EnsureStyles(Binding source)
    {
        if (displayBinding is not null) return;
        displayBinding = new Binding(source.Path.Path) { Mode = BindingMode.OneWay, Converter = CellTextConverter.Instance, TargetNullValue = "NULL" };
        displayStyle = NullStyle(typeof(TextBlock), source.Path.Path);
        selectionStyle = NullStyle(typeof(TextBox), source.Path.Path);
    }
    private static Style NullStyle(Type type, string path)
    {
        var style = new Style(type);
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Ink")));
        var trigger = new DataTrigger { Binding = new Binding(path) { Converter = CellNullConverter.Instance, TargetNullValue = true }, Value = true };
        trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Muted")));
        trigger.Setters.Add(new Setter(TextBlock.FontStyleProperty, FontStyles.Italic));
        trigger.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, "Valor nulo; distinto de una cadena vacía."));
        style.Triggers.Add(trigger); style.Seal(); return style;
    }
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        if (Binding is Binding binding) { EnsureStyles(binding); text.Style = displayStyle; text.SetBinding(TextBlock.TextProperty, displayBinding); }
        else if (Binding is { } other) text.SetBinding(TextBlock.TextProperty, other);
        return text;
    }
    protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
    {
        var text = new TextBox
        {
            IsReadOnly = true, IsReadOnlyCaretVisible = true, IsTabStop = false,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
            Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        text.SetResourceReference(TextBox.CaretBrushProperty, "Ink");
        text.SetResourceReference(TextBox.SelectionBrushProperty, "SelectionBrush");
        if (Binding is Binding binding)
        {
            EnsureStyles(binding); text.Style = selectionStyle; text.SetBinding(TextBox.TextProperty, displayBinding);
        }
        else if (Binding is { } other) text.SetBinding(TextBox.TextProperty, other);
        return text;
    }
    protected override object PrepareCellForEdit(FrameworkElement element, RoutedEventArgs args)
    {
        // Editing mode is used only to select text; never replace text on a typing gesture.
        var text = (TextBox)element; text.IsReadOnly = true; text.Focus(); text.SelectAll(); return text.Text;
    }
    protected override bool CommitCellEdit(FrameworkElement editingElement) => true;
    public override void OnPastingCellClipboardContent(object item, object cellContent) { } // Results stay read-only, including paste gestures.
}
public sealed class CellTextConverter : IValueConverter
{
    public static CellTextConverter Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is null or DBNull ? "NULL" : value.ToString() ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
public sealed class CellNullConverter : IValueConverter
{
    public static CellNullConverter Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is null or DBNull;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
