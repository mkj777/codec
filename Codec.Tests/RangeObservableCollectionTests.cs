using System.Collections.Specialized;
using Codec.Helpers;
using Xunit;

namespace Codec.Tests
{
    public sealed class RangeObservableCollectionTests
    {
        private static RangeObservableCollection<int> Collection(params int[] items)
        {
            RangeObservableCollection<int> collection = new();
            foreach (int item in items)
                collection.Add(item);
            return collection;
        }

        private static List<NotifyCollectionChangedAction> Record(RangeObservableCollection<int> collection)
        {
            List<NotifyCollectionChangedAction> actions = new();
            collection.CollectionChanged += (_, e) => actions.Add(e.Action);
            return actions;
        }

        [Fact]
        public void SyncTo_SmallDiff_ProducesTheTargetOrderWithoutAReset()
        {
            RangeObservableCollection<int> collection = Collection(1, 2, 3, 4, 5);
            List<NotifyCollectionChangedAction> actions = Record(collection);

            collection.SyncTo(new[] { 1, 3, 6, 4, 5 });

            Assert.Equal(new[] { 1, 3, 6, 4, 5 }, collection);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Move, actions);
            Assert.True(actions.Count <= RangeObservableCollection<int>.MaxInPlaceChanges);
        }

        [Fact]
        public void SyncTo_Reorder_StaysInPlace()
        {
            RangeObservableCollection<int> collection = Collection(1, 2, 3, 4);
            List<NotifyCollectionChangedAction> actions = Record(collection);

            collection.SyncTo(new[] { 2, 1, 3, 4 });

            Assert.Equal(new[] { 2, 1, 3, 4 }, collection);
            Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
        }

        [Fact]
        public void SyncTo_SameContent_RaisesNothing()
        {
            RangeObservableCollection<int> collection = Collection(1, 2, 3);
            List<NotifyCollectionChangedAction> actions = Record(collection);

            collection.SyncTo(new[] { 1, 2, 3 });

            Assert.Empty(actions);
        }

        [Fact]
        public void SyncTo_LargeDiff_ResetsOnceAndEndsInTargetOrder()
        {
            RangeObservableCollection<int> collection = Collection(Enumerable.Range(0, 50).ToArray());
            List<NotifyCollectionChangedAction> actions = Record(collection);
            int[] target = Enumerable.Range(25, 50).Reverse().ToArray();

            collection.SyncTo(target);

            Assert.Equal(target, collection);
            Assert.Equal(new[] { NotifyCollectionChangedAction.Reset }, actions);
        }

        [Fact]
        public void SyncTo_ClearingManyItems_ResetsOnce()
        {
            RangeObservableCollection<int> collection = Collection(Enumerable.Range(0, 20).ToArray());
            List<NotifyCollectionChangedAction> actions = Record(collection);

            collection.SyncTo(Array.Empty<int>());

            Assert.Empty(collection);
            Assert.Equal(new[] { NotifyCollectionChangedAction.Reset }, actions);
        }
    }
}
