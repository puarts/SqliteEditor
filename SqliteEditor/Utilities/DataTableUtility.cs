using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SqliteEditor.Utilities
{
    public static class DataTableUtility
    {
        /// <summary>
        /// 整数型の列なら「最大値 + 1」(値がなければ 1)を、それ以外の型なら null を返します。
        /// </summary>
        public static long? EstimateNewIntegerKey(DataTable table, string columnName)
        {
            var type = table.Columns[columnName]!.DataType;
            if (type != typeof(long) && type != typeof(int) && type != typeof(short) && type != typeof(byte))
            {
                return null;
            }

            var values = table.Rows.Cast<DataRow>()
                .Where(row => row.RowState != DataRowState.Deleted && row[columnName] is not DBNull)
                .Select(row => Convert.ToInt64(row[columnName]))
                .ToArray();
            return values.Length == 0 ? 1 : values.Max() + 1;
        }

        public static bool AreTablesEqual(DataTable dt1, DataTable dt2)
        {
            if (dt1 == null && dt2 != null) { return false; }
            if (dt1 != null && dt2 == null) { return false; }
            if (dt1 == null && dt2 == null) { return true; }
            if (dt1!.Rows.Count != dt2!.Rows.Count) { return false; }

            for (int rowIndex = 0; rowIndex < dt2.Rows.Count; rowIndex++)
            {
                for (int colIndex = 0; colIndex < dt2.Columns.Count; colIndex++)
                {
                    if (!dt1.Rows[rowIndex][colIndex].Equals(
                        dt2.Rows[rowIndex][colIndex]))
                    {
                        return false;
                    }
                }
            }
            return true;
        }
    }
}
