using System;
using System.ComponentModel;
using System.Data;
using System.Windows.Data;
using System.Windows.Threading;

namespace SqliteEditor.ViewModels
{
    public class EditableDataViewCollection : ListCollectionView, IEditableCollectionView
    {
        private readonly DataView _source;
        private readonly Dispatcher _dispatcher;
        private DataRowView? _newRow;
        private bool _refreshPending;
        private bool _refreshScheduled;

        public EditableDataViewCollection(DataView source) : base(source)
        {
            _source = source;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _source.ListChanged += Source_ListChanged;
        }

        private void Source_ListChanged(object? sender, ListChangedEventArgs e)
        {
            if (e.ListChangedType != ListChangedType.ItemChanged)
            {
                RequestRefresh();
            }
        }

        private void RequestRefresh()
        {
            _refreshPending = true;
            if (_refreshScheduled) return;
            _refreshScheduled = true;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshWhenReady));
        }

        private void RefreshWhenReady()
        {
            _refreshScheduled = false;
            if (!_refreshPending || IsEditingItem || _newRow is not null) return;
            _refreshPending = false;
            Refresh();
        }

        // ListCollectionView cannot construct DataRowView; DataView must create new rows.
        bool IEditableCollectionView.CanAddNew => _source.AllowNew && _newRow is null && !IsEditingItem;
        bool IEditableCollectionView.IsAddingNew => _newRow is not null;
        object? IEditableCollectionView.CurrentAddItem => _newRow;

        object IEditableCollectionView.AddNew()
        {
            if (!_source.AllowNew || _newRow is not null || IsEditingItem)
            {
                throw new InvalidOperationException("Cannot add a new row while adding or editing a row.");
            }
            _newRow = _source.AddNew();
            return _newRow;
        }

        void IEditableCollectionView.CommitNew()
        {
            if (_newRow is null) return;
            _newRow.EndEdit();
            _newRow = null;
            if (_refreshPending) RequestRefresh();
        }

        void IEditableCollectionView.CancelNew()
        {
            if (_newRow is null) return;
            _newRow.CancelEdit();
            _newRow = null;
            if (_refreshPending) RequestRefresh();
        }

        void IEditableCollectionView.CommitEdit()
        {
            base.CommitEdit();
            if (_refreshPending) RequestRefresh();
        }

        void IEditableCollectionView.CancelEdit()
        {
            base.CancelEdit();
            if (_refreshPending) RequestRefresh();
        }
    }
}
