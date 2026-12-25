using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace HunterPie.UI.Overlay.Widgets.Monster.Views;

// A target switch replaces the collection, but most rows still use the same
// template. Keep the presenters in this bar and rebind their content by index.
internal sealed class MonsterDetailPanel : ItemsControl
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(IList), typeof(MonsterDetailPanel),
        new PropertyMetadata(null, (owner, _) => ((MonsterDetailPanel)owner).RefreshSource()));

    public IList Rows
    {
        get => (IList)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public DataTemplate RowTemplate { get; set; }
    private IList _source;

    public MonsterDetailPanel()
    {
        IsVisibleChanged += (_, _) => RefreshSource();
    }

    private void RefreshSource()
    {
        IList next = IsVisible ? Rows : null;
        if (ReferenceEquals(next, _source))
            return;

        if (_source is INotifyCollectionChanged old)
            CollectionChangedEventManager.RemoveHandler(old, OnChanged);
        _source = next;
        if (next is INotifyCollectionChanged current)
            CollectionChangedEventManager.AddHandler(current, OnChanged);

        if (next == null)
        {
            // Compact mode and hidden widgets retain no item data or listeners.
            foreach (ContentPresenter row in Items)
                row.Content = null;
            return;
        }
        RefreshRows();
    }

    private void OnChanged(object sender, NotifyCollectionChangedEventArgs e) => RefreshRows();

    private void RefreshRows()
    {
        int count = _source.Count;
        while (Items.Count > count)
            Items.RemoveAt(Items.Count - 1);
        for (int i = 0; i < count; i++)
        {
            if (i == Items.Count)
                Items.Add(new ContentPresenter { ContentTemplate = RowTemplate });
            ((ContentPresenter)Items[i]).Content = _source[i];
        }
    }
}
