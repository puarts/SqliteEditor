using FluentAssertions;
using SqliteEditor.Utilities;
using SqliteEditorTest.Utilities;
using System.Data;
using System.Data.SQLite;
using System.IO;

namespace SqliteEditorTest;

[TestClass]
public class SqliteRecordTests
{
    [TestMethod]
    public void UpdateRecord_UpdatesOnlyRowWithSamePrimaryKey()
    {
        using var directory = new ScopedDirectoryCreator();
        var path = Path.Combine(directory.DirectoryPath, "update.db");
        SQLiteConnection.CreateFile(path);
        SqliteUtility.ExecuteNonQuery(path, "CREATE TABLE sample (key TEXT, num INTEGER, name TEXT, PRIMARY KEY (key, num))");
        SqliteUtility.ExecuteNonQuery(path, "INSERT INTO sample VALUES ('a', 1, 'x'), ('a', 2, 'y'), ('b', 1, 'z')");
        var table = SqliteUtility.ReadTable(path, "SELECT * FROM sample");
        table.Rows[0]["name"] = "changed";

        var count = SqliteUtility.UpdateRecord(path, "sample", table.Rows[0], SqliteUtility.GetTableSchema(path, "sample"));

        count.Should().Be(1);
        SqliteUtility.ReadTable(path, "SELECT name FROM sample ORDER BY key, num").Rows
            .Cast<DataRow>().Select(x => (string)x["name"])
            .Should().Equal("changed", "y", "z");
    }

    [TestMethod]
    public void EstimateNewIntegerKey_HandlesEmptyAndNonIntegerColumns()
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(long));
        table.Columns.Add("key", typeof(string));

        DataTableUtility.EstimateNewIntegerKey(table, "id").Should().Be(1);
        DataTableUtility.EstimateNewIntegerKey(table, "key").Should().BeNull();

        table.Rows.Add(5L, "a");
        table.Rows.Add(DBNull.Value, "b");
        DataTableUtility.EstimateNewIntegerKey(table, "id").Should().Be(6);
    }
}
