using FluentAssertions;
using SqliteEditor;
using SqliteEditor.Utilities;
using SqliteEditorTest.Utilities;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SqliteEditorTest;

[TestClass]
public class SqliteFilterTests
{
    [TestMethod]
    public void SelectMatchingRows_PreservesColumnCollationAndAffinity()
    {
        using var directory = new ScopedDirectoryCreator();
        var path = Path.Combine(directory.DirectoryPath, "schema.db");
        SQLiteConnection.CreateFile(path);
        SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE sample (name TEXT COLLATE NOCASE, amount NUMERIC)");
        SqliteUtility.ExecuteNonQuery(path, "INSERT INTO sample VALUES ('Example', 12), ('Other', 12)");
        var table = SqliteUtility.ReadTable(path, "SELECT * FROM sample");
        table.TableName = "sample";

        SqliteUtility.SelectMatchingRows(path, table, "name = 'example' AND amount = '12'")
            .Should().BeEquivalentTo(new[] { table.Rows[0] });
    }

    [TestMethod]
    public void SelectMatchingRows_UsesSqliteExpressionsOnCurrentRows()
    {
        using var directory = new ScopedDirectoryCreator();
        var path = Path.Combine(directory.DirectoryPath, "filter.db");
        SQLiteConnection.CreateFile(path);
        SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE support (id INTEGER, name1 TEXT, name2 TEXT, name TEXT, score INTEGER)");
        SqliteUtility.ExecuteNonQuery(path, "INSERT INTO support VALUES (1, 'フィアナ', 'Other', 'First', 5), (2, 'Other', 'フィアナ', 'Second', 10), (3, 'Other', NULL, 'Third', 15)");
        var table = SqliteUtility.ReadTable(path, "SELECT * FROM support");
        table.TableName = "support";
        table.Rows[0]["name1"] = "Changed";
        table.Rows.Add(4L, "フィアナ", "Other", "Fourth", 20L);

        var matches = SqliteUtility.SelectMatchingRows(path, table, "\"フィアナ\" in (name1,name2)");

        matches.Should().BeEquivalentTo(new[] { table.Rows[1], table.Rows[3] });
        SqliteUtility.SelectMatchingRows(path, table, "name1 = 'Changed' or name2 = 'フィアナ'")
            .Should().BeEquivalentTo(new[] { table.Rows[0], table.Rows[1] });
        SqliteUtility.SelectMatchingRows(path, table, "\"score\" >= 10 AND name2 IS NULL")
            .Should().BeEquivalentTo(new[] { table.Rows[2] });
        SqliteUtility.SelectMatchingRows(path, table, "id IN (SELECT id FROM support WHERE score >= 15)")
            .Should().BeEquivalentTo(new[] { table.Rows[2], table.Rows[3] });
        SqliteUtility.ReadTable(path, "SELECT * FROM support").Rows.Count.Should().Be(3);
    }

    [TestMethod]
    public void SelectMatchingRows_HandlesDuplicateRowsAndInternalColumnNameCollision()
    {
        using var directory = new ScopedDirectoryCreator();
        var path = Path.Combine(directory.DirectoryPath, "filter.db");
        SQLiteConnection.CreateFile(path);
        SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE \"support table\" (\"__sqliteeditor_filter_row_id\" TEXT, value TEXT)");
        SqliteUtility.ExecuteNonQuery(path, "INSERT INTO \"support table\" VALUES ('x', 'same'), ('x', 'same'), ('y', 'other')");
        var table = SqliteUtility.ReadTable(path, "SELECT * FROM \"support table\"");
        table.TableName = "support table";

        var matches = SqliteUtility.SelectMatchingRows(path, table, "value = 'same'");

        matches.Should().BeEquivalentTo(new[] { table.Rows[0], table.Rows[1] });
        Action invalidFilter = () => SqliteUtility.SelectMatchingRows(path, table, "value IN (");
        invalidFilter.Should().Throw<SQLiteException>();
    }

    [TestMethod]
    public void AddRowCommand_UpdatesGridAndDatabaseWithoutReopeningTable()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var directory = new ScopedDirectoryCreator();
                var path = Path.Combine(directory.DirectoryPath, "add.db");
                SQLiteConnection.CreateFile(path);
                SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE sample (id INTEGER PRIMARY KEY, name TEXT)");
                SqliteUtility.ExecuteNonQuery(path, "INSERT INTO sample VALUES (1, 'First')");
                var main = new MainViewModel();
                main.DatabasePath.Path.Value = path;
                var table = main.SelectedTable.Value;
                var grid = new DataGrid { ItemsSource = table.FilteredRows };
                grid.Items.OfType<DataRowView>().Count().Should().Be(1);
                var selected = grid.Items.OfType<DataRowView>().Single();
                grid.SelectedItem = selected;
                var notifications = 0;
                ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => notifications++;

                main.AddRowCommand.Execute();
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);

                grid.Items.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(2, 1);
                notifications.Should().BeGreaterThan(0);
                grid.SelectedItem.Should().BeSameAs(selected);
                SqliteUtility.ReadTable(path, "SELECT * FROM sample").Rows.Count.Should().Be(2);

                var editable = (IEditableCollectionView)grid.Items;
                editable.EditItem(grid.Items[0]);
                notifications = 0;
                main.AddRowCommand.Execute();
                frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                notifications.Should().Be(0);
                editable.CommitEdit();
                frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                notifications.Should().BeGreaterThan(0);
                grid.Items.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(3, 2, 1);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    public void FilteredRows_CombinesFiltersAndTracksChanges()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var directory = new ScopedDirectoryCreator();
                var path = Path.Combine(directory.DirectoryPath, "filter.db");
                SQLiteConnection.CreateFile(path);
                SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE support (id INTEGER, name TEXT, name1 TEXT, name2 TEXT)");
                SqliteUtility.ExecuteNonQuery(path, "INSERT INTO support VALUES (1, 'First', 'フィアナ', 'Other'), (2, 'Second', 'Other', 'フィアナ'), (3, 'Third', 'Other', 'Other')");
                var main = new MainViewModel();
                main.DatabasePath.Path.Value = path;
                var table = main.SelectedTable.Value;
                var grid = new DataGrid { ItemsSource = table.FilteredRows, AutoGenerateColumns = true };
                grid.Measure(new System.Windows.Size(800, 600));
                grid.Arrange(new System.Windows.Rect(0, 0, 800, 600));
                grid.UpdateLayout();
                grid.Columns.Select(column => column.SortMemberPath).Should().Contain(new[] { "id", "name", "name1", "name2" });
                var editable = (IEditableCollectionView)grid.Items;
                editable.CanAddNew.Should().BeTrue();
                table.RowFilter.Value = "\"フィアナ\" IN (name1, name2)";
                table.FilteredRows.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(2, 1);
                table.RowNameFilter.Value = "Second";
                table.FilteredRows.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(2);
                table.RowNameFilter.Value = "";
                var editedRow = table.FilteredRows.OfType<DataRowView>().Single(row => (long)row["id"] == 1);
                editable.EditItem(editedRow);
                editedRow["name1"] = "Other";
                editable.CommitEdit();
                table.DataTable.Rows.Add(4L, "Fourth", "フィアナ", "Other");
                var newRow = (DataRowView)editable.AddNew();
                editable.IsAddingNew.Should().BeTrue();
                newRow["id"] = 5L;
                newRow["name"] = "Fifth";
                newRow["name1"] = "フィアナ";
                newRow["name2"] = "Other";
                editable.CommitNew();
                editable.IsAddingNew.Should().BeFalse();
                var cancelledRow = (DataRowView)editable.AddNew();
                cancelledRow["id"] = 6L;
                editable.CancelNew();
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                table.FilteredRows.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(5, 4, 2);
                table.RowFilter.Value = "name1 IN (";
                main.Log.Value.Should().Contain("エラー:");
                table.FilteredRows.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(5, 4, 2);
                table.DataTable.Rows.Remove(table.DataTable.Rows[1]);
                frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                table.FilteredRows.OfType<DataRowView>().Select(row => (long)row["id"]).Should().Equal(5, 4);
                table.RowFilter.Value = "";
                table.FilteredRows.OfType<DataRowView>().Count().Should().Be(4);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
