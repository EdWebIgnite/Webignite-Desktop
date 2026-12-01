using Avalonia;
using Avalonia.Controls;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Makes the element it is set on (usually the table's card) a table: <c>c:Table.Columns="150,*,130,=28"</c>
/// says its columns (<see cref="TableColumns"/>) and <c>c:Table.Key="invoices"</c> the name its dragged widths
/// are remembered under. Its <see cref="TableHead"/> and every <see cref="TableRow"/> inside lay their cells out
/// from the same columns, picking a cell's column with <c>Grid.Column</c> (and <c>Grid.ColumnSpan</c>), so the
/// headings and the rows line up without each row holding a grid of its own, and a long list stays light.
/// </summary>
public static class Table
{
    /// <summary>The room between a column's edge and what is in it, either side. The heading's text sits as far in.</summary>
    public const double CellInset = 12;

    public static readonly AttachedProperty<string?> ColumnsProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Columns", typeof(Table));

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Key", typeof(Table));

    /// <summary>The table a row or heading belongs to, passed down from the element that has the columns.</summary>
    public static readonly AttachedProperty<TableState?> StateProperty =
        AvaloniaProperty.RegisterAttached<Control, TableState?>("State", typeof(Table), inherits: true);

    public static string? GetColumns(Control control) => control.GetValue(ColumnsProperty);
    public static void SetColumns(Control control, string? value) => control.SetValue(ColumnsProperty, value);
    public static string? GetKey(Control control) => control.GetValue(KeyProperty);
    public static void SetKey(Control control, string? value) => control.SetValue(KeyProperty, value);
    public static TableState? GetState(Control control) => control.GetValue(StateProperty);

    static Table()
    {
        ColumnsProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            var table = e.NewValue is string spec && spec.Length > 0;
            control.SetValue(StateProperty, table ? new TableState((string)e.NewValue!, GetKey(control)) : null);
            if (table)
                Looks.Table(control);
        });
        KeyProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (GetColumns(control) is { Length: > 0 } spec)
                control.SetValue(StateProperty, new TableState(spec, e.NewValue as string));
        });
    }
}

/// <summary>
/// One table's columns as they are now, shared by its heading and rows. Dragging a divider changes them here,
/// and every row on screen lays itself out again; the widths are saved under the table's key when the drag ends.
/// </summary>
public sealed class TableState
{
    private readonly string spec;
    private readonly HashSet<TableRow> rows = [];

    public TableState(string spec, string? key)
    {
        this.spec = spec;
        Key = key;
        Columns = TableColumns.Restore(spec, key is null ? null : App.Services?.Settings.TableWidths(key));
    }

    public string? Key { get; }

    public IReadOnlyList<TableColumn> Columns { get; private set; }

    /// <summary>Raised when the widths change, for the rows to lay out again.</summary>
    public event EventHandler? Changed;

    /// <summary>The rows on screen now: the ones a double-click on a divider fits the column to.</summary>
    internal IReadOnlyCollection<TableRow> Rows => rows;

    internal void Join(TableRow row) => rows.Add(row);

    internal void Leave(TableRow row) => rows.Remove(row);

    public void Resize(int column, double width, double room) => Set(TableColumns.Resize(Columns, column, width, room));

    public void Fit(int column, double content, double room) => Set(TableColumns.Fit(Columns, column, content, room));

    /// <summary>Back to the widths the page gives the table.</summary>
    public void Reset() => Set(TableColumns.Parse(spec));

    /// <summary>Keeps the widths for next time, under the table's key.</summary>
    public void Save()
    {
        if (Key is not null && App.Services?.Settings is { } settings)
            settings.SetTableWidths(Key, TableColumns.Save(Columns));
    }

    private void Set(IReadOnlyList<TableColumn> columns)
    {
        if (ReferenceEquals(columns, Columns) || columns.SequenceEqual(Columns))
            return;
        Columns = columns;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
