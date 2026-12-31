using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SqliteEditor.Utilities
{
    public static class SqliteUtility
    {
        public static int ExecuteNonQuery(string dbPath, string query)
        {
            // 接続先を指定
            var sqlConnectionSb = new SQLiteConnectionStringBuilder { DataSource = dbPath };
            using var conn = new SQLiteConnection(sqlConnectionSb.ToString());
            using var command = conn.CreateCommand();

            // 接続
            conn.Open();

            // コマンドの実行処理
            command.CommandText = query;
            return command.ExecuteNonQuery();
        }

        /// <summary>
        /// 主キー(なければ id 列)が一致するレコードを更新し、更新件数を返します。
        /// </summary>
        public static int UpdateRecord(string dbPath, string tableName, DataRow row, DataTable schema)
        {
            var keyColumns = schema.Rows.Cast<DataRow>()
                .Where(x => Convert.ToInt64(x["pk"]) > 0)
                .Select(x => (string)x["name"])
                .ToList();
            if (keyColumns.Count == 0 && FindIndexOfSpecifiedColumn(schema, "id") >= 0)
            {
                keyColumns.Add("id");
            }
            if (keyColumns.Count == 0)
            {
                throw new InvalidOperationException($"テーブル \"{tableName}\" には主キーも id 列もないため、更新対象を特定できません。");
            }

            var conditions = keyColumns.Select(name =>
            {
                var value = row[FindIndexOfSpecifiedColumn(schema, name)];
                if (value is DBNull)
                {
                    throw new InvalidOperationException($"{name} が空のため、更新対象を特定できません。");
                }
                var literal = value is long or int or short or byte ? value.ToString() : ConvertSqliteCellValue(value);
                return $"{name}={literal}";
            });

            var cols = string.Join(",", EnumerateColumnNames(schema));
            var values = string.Join(",", row.ItemArray.Select(x => ConvertSqliteCellValue(x)));
            var sql = $"UPDATE {tableName} set ({cols}) = ({values}) where {string.Join(" and ", conditions)};";
            return ExecuteNonQuery(dbPath, sql);
        }

        public static void UpdateRecordById(
            string dbPath, string tableName, DataRow row, DataTable schema, string idColumnName = "id")
        {
            var cols = string.Join(",", EnumerateColumnNames(schema));
            var values = string.Join(",", row.ItemArray.Select(x => ConvertSqliteCellValue(x)));
            int idIndex = FindIndexOfSpecifiedColumn(schema, idColumnName);
            if (idIndex < 0)
            {
                return;
            }

            var id = row.ItemArray[idIndex];
            var sql = $"UPDATE {tableName} set ({cols}) = ({values}) where {idColumnName}={id};";
            SqliteUtility.ExecuteNonQuery(dbPath, sql);
        }

        public static void AddRow(string dbPath, string tableName, DataRow row)
        {
            var values = string.Join(",", row.ItemArray.Select(x => ConvertSqliteCellValue(x)));
            var sql = $"INSERT INTO {tableName} VALUES({values});";
            ExecuteNonQuery(dbPath, sql);
        }

        public static IEnumerable<string> EnumerateColumnNames(DataTable schema)
        {
            foreach (DataRow row in schema.Rows)
            {
                yield return (string)(row.ItemArray[1] ?? throw new Exception());
            }
        }

        public static IEnumerable<string> EnumerateTableNames(string dbPath)
        {
            string ListTableSql = $"SELECT name FROM sqlite_master WHERE type = 'table'";

            var sqlConnectionSb = new SQLiteConnectionStringBuilder { DataSource = dbPath };
            using var connection = new SQLiteConnection(sqlConnectionSb.ToString());
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = ListTableSql;
            using (var reader = command.ExecuteReader())
            {
                if (reader.HasRows)
                {
                    while (reader.Read())
                    {
                        var name = (string)reader["name"];
                        yield return name;
                    }
                }
            }
        }

        public static DataTable GetTableSchema(string dbPath, string tableName)
        {
            var sql = $"PRAGMA TABLE_INFO('{tableName}')";
            return ReadTable(dbPath, sql);
        }

        public static void CopyValuesForSpecifiedColumn(
            string sourcePath,
            string targetPath,
            string tableName,
            string columnName,
            string idColumnName)
        {
            var sourceTable = SqliteUtility.ReadTable(sourcePath, $"select * from {tableName}");
            var targetTable = SqliteUtility.ReadTable(targetPath, $"select * from {tableName}");
            SqliteUtility.CopyValuesForSpecifiedColumn(
                sourceTable,
                targetTable,
                columnName,
                idColumnName);
            SqliteUtility.WriteTable(targetPath, tableName, targetTable);
        }

        public static void CopyValuesForSpecifiedColumn(
            DataTable source,
            DataTable target,
            string columnName, 
            string idColumnName)
        {
            Dictionary<string, DataRow> targetIdToRowDict = new();
            foreach (DataRow targetRow in target.Rows)
            {
                var key = targetRow[idColumnName]?.ToString();
                if (string.IsNullOrEmpty(key))
                {
                    continue; // IDがnullの場合はスキップ
                }
                targetIdToRowDict.Add(key, targetRow);
            }

            foreach (DataRow sourceRow in source.Rows)
            {
                var key = sourceRow[idColumnName]?.ToString();
                if (string.IsNullOrEmpty(key))
                {
                    continue; // IDがnullの場合はスキップ
                }

                if (!targetIdToRowDict.TryGetValue(key, out DataRow? targetRow))
                {
                    continue; // 対応する行が見つからない場合はスキップ
                }

                var value = sourceRow[columnName];
                targetRow[columnName] = value;
            }
        }

        public static DataTable ReadTable(string dbPath, string sql, Action<string, Exception>? errorLogAction = null)
        {
            DataTable table = new();
            var sqlConnectionSb = new SQLiteConnectionStringBuilder { DataSource = dbPath };
            using (var connection = new SQLiteConnection(sqlConnectionSb.ToString()))
            {
                connection.Open();

                using (SQLiteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = sql;

                    using SQLiteDataReader reader = cmd.ExecuteReader();
                    try
                    {
                        var columns = reader.GetColumnSchema();
                        foreach (var column in columns)
                        {
                            if (column.DataType is not null)
                            {
                                table.Columns.Add(column.ColumnName, column.DataType);
                            }
                            else
                            {
                                table.Columns.Add(column.ColumnName);
                            }
                        }
                        while (reader.Read())
                        {
                            var row = table.NewRow();
                            List<object?> values = new();
                            foreach (var column in columns)
                            {
                                try
                                {
                                    var cellValue = reader.GetValue(column.ColumnName);
                                    row[column.ColumnName] = cellValue;
                                }
                                catch (Exception exception)
                                {
                                    row[column.ColumnName] = DBNull.Value;
                                    errorLogAction?.Invoke($"Failed to get value of {column.ColumnName}({column.DataTypeName})", exception);
                                }
                            }
                            table.Rows.Add(row);
                        }
                    }
                    finally
                    {
                        reader.Close();
                    }

                    //SQLiteDataAdapter adapter = new(cmd);
                    //adapter.Fill(table);
                }
            }
            return table;
        }

        public static HashSet<DataRow> SelectMatchingRows(string dbPath, DataTable table, string filter)
        {
            static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

            var tableName = QuoteIdentifier(table.TableName);
            var rowIdName = "__sqliteeditor_filter_row_id";
            while (table.Columns.Cast<DataColumn>().Any(column =>
                string.Equals(column.ColumnName, rowIdName, StringComparison.OrdinalIgnoreCase)))
            {
                rowIdName += "_";
            }
            var rowId = QuoteIdentifier(rowIdName);
            var connectionString = new SQLiteConnectionStringBuilder { DataSource = dbPath, ReadOnly = true };
            using var connection = new SQLiteConnection(connectionString.ToString());
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            // A temporary table shadows the original so filtering includes unsaved edits.
            var columnSchema = connection.GetSchema("Columns", new[] { "main", null, table.TableName, null });
            var columns = table.Columns.Cast<DataColumn>().ToArray();
            var definitions = new List<string>();
            foreach (var column in columns)
            {
                var schema = columnSchema.Rows.Cast<DataRow>().First(row =>
                    string.Equals((string)row["COLUMN_NAME"], column.ColumnName, StringComparison.OrdinalIgnoreCase));
                var declaredType = Convert.ToString(schema["DATA_TYPE"]) ?? "";
                string affinity;
                if (declaredType.Contains("INT", StringComparison.OrdinalIgnoreCase)) affinity = "INTEGER";
                else if (declaredType.Contains("CHAR", StringComparison.OrdinalIgnoreCase)
                    || declaredType.Contains("CLOB", StringComparison.OrdinalIgnoreCase)
                    || declaredType.Contains("TEXT", StringComparison.OrdinalIgnoreCase)) affinity = "TEXT";
                else if (declaredType.Length == 0 || declaredType.Contains("BLOB", StringComparison.OrdinalIgnoreCase)) affinity = "BLOB";
                else if (declaredType.Contains("REAL", StringComparison.OrdinalIgnoreCase)
                    || declaredType.Contains("FLOA", StringComparison.OrdinalIgnoreCase)
                    || declaredType.Contains("DOUB", StringComparison.OrdinalIgnoreCase)) affinity = "REAL";
                else affinity = "NUMERIC";
                var collation = Convert.ToString(schema["COLLATION_NAME"]);
                definitions.Add($"{QuoteIdentifier(column.ColumnName)} {affinity}"
                    + (string.IsNullOrEmpty(collation) ? "" : $" COLLATE {QuoteIdentifier(collation)}"));
            }
            definitions.Add($"{rowId} INTEGER");
            command.CommandText = $"CREATE TEMP TABLE {tableName} ({string.Join(", ", definitions)})";
            command.ExecuteNonQuery();

            var columnNames = string.Join(", ", columns.Select(column => QuoteIdentifier(column.ColumnName)));
            var parameters = columns.Select((column, index) => "@value" + index).ToArray();
            command.CommandText = $"INSERT INTO temp.{tableName} ({columnNames}, {rowId}) VALUES ({string.Join(", ", parameters)}, @rowId)";
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(new SQLiteParameter(parameter));
            }
            command.Parameters.Add(new SQLiteParameter("@rowId"));
            var rows = new List<DataRow>();
            foreach (DataRow row in table.Rows)
            {
                if (row.RowState == DataRowState.Deleted) continue;
                for (int i = 0; i < columns.Length; i++)
                {
                    command.Parameters[i].Value = row[columns[i]];
                }
                command.Parameters[columns.Length].Value = rows.Count;
                command.ExecuteNonQuery();
                rows.Add(row);
            }

            command.Parameters.Clear();
            command.CommandText = $"SELECT {rowId} FROM temp.{tableName} WHERE ({filter})";
            var matches = new HashSet<DataRow>();
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    matches.Add(rows[reader.GetInt32(0)]);
                }
            }
            transaction.Commit();
            return matches;
        }

        public static void WriteTables(string path, IEnumerable<DataTable> tables)
        {
            foreach (var table in tables)
            {
                SqliteUtility.WriteTable(path, table.TableName, table);
            }
        }

        private static string ConvertSqliteCellValue(object? source)
        {
            if (source is null or System.DBNull)
            {
                return "null";
            }
            string str;
            if (source is bool boolValue)
            {
                // 本当は 1、0にしないといけないけど、自分のDBの互換性のためにtrueにしておく
                return boolValue ? "'true'" : "null";
            }
            else if (source is DateTime dateTime)
            {
                return $"'{dateTime.ToString("yyyy-MM-dd")}'";
            }
            else
            {
                str = source.ToString()!.Replace("'", "''");
                return $"'{str}'";
            }
        }

        public static int FindIndexOfSpecifiedColumn(DataTable schema, string columnName)
        {
            int index = 0;
            foreach (DataRow row in schema.Rows)
            {
                var colName = (string)(row.ItemArray[1] ?? throw new Exception());
                if (colName == columnName) return index;
                ++index;
            }
            return -1;
        }


        public static DataTable WriteTable(string dbPath, string tableName, DataTable table)
        {
            var sqlConnectionSb = new SQLiteConnectionStringBuilder { DataSource = dbPath };
            using (SQLiteConnection connection = new(sqlConnectionSb.ToString()))
            {
                connection.Open();
                try
                {
                    using SQLiteTransaction trans = connection.BeginTransaction();

                    try
                    {
                        var sql = "delete from " + tableName + ";";

                        foreach (DataRow row in table.Rows)
                        {
                            var values = string.Join(",", row.ItemArray.Select(x => ConvertSqliteCellValue(x))); 
                            sql += $"INSERT INTO {tableName} VALUES({values});";
                        }

                        using var command = connection.CreateCommand();
                        {
                            command.CommandText = sql;
                            command.ExecuteNonQuery();
                        }


                        //コミット
                        trans.Commit();
                    }
                    catch
                    {
                        trans.Rollback();
                        throw;
                    }
                }
                finally
                {
                    connection.Close();
                }
            }
            return table;
        }
    }
}
