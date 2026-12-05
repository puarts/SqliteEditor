using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using SqliteEditor.Extensions;
using SqliteEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Linq;
using System.Reactive.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Threading;

namespace SqliteEditor.ViewModels
{
    public class TableViewModel : CompositeDisposableBase
    {
        private bool _isDirty = false;
        private DataTable _dirtySourceTable;
        private DataTable _dataTable;
        private DataTable _schema;

        public TableViewModel(
            DataTable data, 
            DataTable schema,
            Action<string> errorLogAction,
            MainViewModel mainViewModel)
        {
            _dataTable = data;
            _schema = schema;
            _dirtySourceTable = data.Copy();
            DatabasePath = mainViewModel.DatabasePath.ActualPath.Value;
            FilteredRows = new EditableDataViewCollection(_dataTable.DefaultView);
            var dispatcher = Dispatcher.CurrentDispatcher;
            string? activeFilter = null;
            bool refreshPending = false;

            void ApplyFilter(string? filter)
            {
                var matches = string.IsNullOrWhiteSpace(filter)
                    ? null
                    : SqliteUtility.SelectMatchingRows(DatabasePath, _dataTable, filter);
                FilteredRows.Filter = matches is null ? null : item =>
                    ((DataRowView)item).IsNew || matches.Contains(((DataRowView)item).Row);
                activeFilter = filter;
            }

            void RefreshFilterAfterChange(object? sender, DataRowChangeEventArgs e)
            {
                if (string.IsNullOrWhiteSpace(activeFilter) || refreshPending) return;
                refreshPending = true;
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    refreshPending = false;
                    try
                    {
                        ApplyFilter(activeFilter);
                    }
                    catch (Exception exception)
                    {
                        errorLogAction(exception.Message);
                    }
                }));
            }

            _dataTable.RowChanged += RefreshFilterAfterChange;
            _dataTable.RowDeleted += RefreshFilterAfterChange;

            foreach (DataColumn col in _dataTable.Columns)
            {
                var columnItem = new ColumnItemViewModel(col.ColumnName);
                ColumnItems.Add(columnItem);

                _ = columnItem.IsVisible.Subscribe(isVisible =>
                {
                    col.ColumnMapping = isVisible ? MappingType.Element : MappingType.Hidden;
                }).AddTo(Disposer);
            }

            _ = RowFilter.StartWith("").CombineLatest(RowNameFilter.StartWith("")).Subscribe(args =>
            {
                var filter = args.First;
                var nameFilter = args.Second;
                var view = _dataTable.DefaultView;
                try
                {
                    List<string> nameFilters = new List<string>();
                    if (!string.IsNullOrEmpty(nameFilter))
                    {
                        foreach (var name in nameFilter.Split(" ", StringSplitOptions.RemoveEmptyEntries))
                        {
                            nameFilters.Add($"name like '%{name}%'");
                        }
                    }
                    view.RowFilter = nameFilters.Count == 0 ? "" : "(" + string.Join(" or ", nameFilters) + ")";
                    ApplyFilter(filter);
                }
                catch (Exception exception)
                {
                    errorLogAction(exception.Message);
                }
            }).AddTo(Disposer);
        }

        public string DatabasePath { get; }

        public string TableName { get => _dataTable.TableName; }

        public ObservableCollection<ColumnItemViewModel> ColumnItems { get; } = new ObservableCollection<ColumnItemViewModel>();

        public ReactiveProperty<string?> RowFilter { get; } = new();
        public ReactiveProperty<string?> RowNameFilter { get; } = new();
        public ListCollectionView FilteredRows { get; }

        public DataTable DataTable
        {
            get => _dataTable;
        }
        public DataTable Schema
        {
            get => _schema;
        }

        public bool IsDirty
        {
            get => _isDirty;
            set => SetProperty(ref _isDirty, value);
        }

        public void UpdateDirtySource()
        {
            _dirtySourceTable = _dataTable.Copy();
            IsDirty = false;
        }

        public void UpdateDirty()
        {
            IsDirty = !DataTableUtility.AreTablesEqual(_dataTable, _dirtySourceTable);
        }

        public IEnumerable<DataColumn> EnumerateColumns()
        {
            foreach (DataColumn col in _dataTable.Columns)
            {
                yield return col;
            }
        }

        public IEnumerable<DataRow> EnumerateRows()
        {
            foreach (DataRow row in _dataTable.Rows)
            {
                yield return row;
            }
        }
    }
}
