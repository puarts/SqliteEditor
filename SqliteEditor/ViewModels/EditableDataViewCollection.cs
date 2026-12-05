using System;
using System.ComponentModel;
using System.Data;
using System.Windows.Data;

namespace SqliteEditor.ViewModels
{
    public class EditableDataViewCollection : ListCollectionView, IEditableCollectionView
    {
        private readonly DataView _source;
        private DataRowView? _newRow;

        public EditableDataViewCollection(DataView source) : base(source)
        {
            _source = source;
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
        }

        void IEditableCollectionView.CancelNew()
        {
            if (_newRow is null) return;
            _newRow.CancelEdit();
            _newRow = null;
        }
    }
}
