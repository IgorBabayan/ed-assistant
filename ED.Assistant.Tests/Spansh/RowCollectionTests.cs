using System.Collections.Specialized;
using ED.Assistant.Plugins.Spansh.ViewModels;

namespace ED.Assistant.Tests.Spansh;

/// <summary>The bound list behind the Expedition groups: few changes for a tick, one reset for a new list.</summary>
public sealed class RowCollectionTests
{
    private sealed record Item(string Name);

    private static readonly Item A = new("A"), B = new("B"), C = new("C"), D = new("D");

    private static (RowCollection<Item> List, List<NotifyCollectionChangedAction> Changes) Create(params Item[] items)
    {
        var list = new RowCollection<Item>();
        list.ResetTo(items);
        var changes = new List<NotifyCollectionChangedAction>();
        list.CollectionChanged += (_, e) => changes.Add(e.Action);
        return (list, changes);
    }

    [Fact]
    public void ResetTo_IsOneReset()
    {
        var (list, changes) = Create(A);
        list.ResetTo([B, C, D]);

        Assert.Equal(new[] { B, C, D }, list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Reset }, changes);
    }

    [Fact]
    public void SyncTo_InsertAtTheHead_IsOneAdd()
    {
        var (list, changes) = Create(B, C);
        list.SyncTo([A, B, C]);

        Assert.Equal(new[] { A, B, C }, list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, changes);
    }

    [Fact]
    public void SyncTo_RemoveTheHead_IsOneRemove()
    {
        var (list, changes) = Create(A, B, C);
        list.SyncTo([B, C]);

        Assert.Equal(new[] { B, C }, list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, changes);
    }

    [Fact]
    public void SyncTo_SameContent_ChangesNothing()
    {
        var (list, changes) = Create(A, B, C);
        list.SyncTo([A, B, C]);

        Assert.Empty(changes);
    }

    [Fact]
    public void SyncTo_MovesRemovesAndInserts_ToTheExactOrder()
    {
        var (list, changes) = Create(A, B, C);
        list.SyncTo([C, D, A]);

        Assert.Equal(new[] { C, D, A }, list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Move, NotifyCollectionChangedAction.Add }, changes);
    }

    [Fact]
    public void SyncTo_FromOrToEmpty_IsOneReset()
    {
        var (list, changes) = Create();
        list.SyncTo([A, B]);
        list.SyncTo([]);
        list.SyncTo([]);

        Assert.Empty(list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Reset }, changes);
    }

    [Fact]
    public void SyncTo_MatchesByReference_NotByValue()
    {
        var copy = new Item("A");
        var (list, _) = Create(A);
        list.SyncTo([copy]);

        Assert.Same(copy, Assert.Single(list));
    }
}
