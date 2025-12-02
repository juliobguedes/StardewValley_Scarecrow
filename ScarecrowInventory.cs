using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewValley;
using SObject = StardewValley.Object;

namespace ScarecrowCollector
{
    /// <summary>
    /// Manages the inventory stored in a scarecrow's modData.
    /// </summary>
    public class ScarecrowInventory
    {
        private const string ModDataKey = "ScarecrowCollector.Inventory";
        private readonly SObject _scarecrow;
        private List<StoredItem> _items;

        public ScarecrowInventory(SObject scarecrow)
        {
            _scarecrow = scarecrow;
            _items = LoadItems();
        }

        /// <summary>
        /// Gets all items currently stored in the scarecrow.
        /// </summary>
        public IList<Item> GetItems()
        {
            var items = new List<Item>();
            foreach (var stored in _items)
            {
                var item = CreateItem(stored);
                if (item != null)
                    items.Add(item);
            }
            return items;
        }

        /// <summary>
        /// Adds an item to the scarecrow's inventory.
        /// </summary>
        public void AddItem(Item item)
        {
            if (item == null || item.Stack <= 0)
                return;

            // Try to stack with existing items
            foreach (var stored in _items)
            {
                if (stored.ItemId == item.ItemId && stored.Quality == GetQuality(item))
                {
                    stored.Stack += item.Stack;
                    SaveItems();
                    return;
                }
            }

            // Add as new item
            _items.Add(new StoredItem
            {
                ItemId = item.ItemId,
                Stack = item.Stack,
                Quality = GetQuality(item)
            });
            SaveItems();
        }

        /// <summary>
        /// Sets the inventory from a list of items (used when closing the chest menu).
        /// </summary>
        public void SetItems(IList<Item> items)
        {
            _items.Clear();
            foreach (var item in items)
            {
                if (item != null && item.Stack > 0)
                {
                    _items.Add(new StoredItem
                    {
                        ItemId = item.ItemId,
                        Stack = item.Stack,
                        Quality = GetQuality(item)
                    });
                }
            }
            SaveItems();
        }

        /// <summary>
        /// Clears all items from the scarecrow's inventory.
        /// </summary>
        public void Clear()
        {
            _items.Clear();
            SaveItems();
        }

        /// <summary>
        /// Gets the count of unique item stacks stored.
        /// </summary>
        public int Count => _items.Count;

        /// <summary>
        /// Gets total number of items stored.
        /// </summary>
        public int TotalItems => _items.Sum(i => i.Stack);

        private List<StoredItem> LoadItems()
        {
            if (_scarecrow.modData.TryGetValue(ModDataKey, out string? json) && !string.IsNullOrEmpty(json))
            {
                try
                {
                    return JsonSerializer.Deserialize<List<StoredItem>>(json) ?? new List<StoredItem>();
                }
                catch
                {
                    return new List<StoredItem>();
                }
            }
            return new List<StoredItem>();
        }

        private void SaveItems()
        {
            if (_items.Count == 0)
            {
                _scarecrow.modData.Remove(ModDataKey);
            }
            else
            {
                _scarecrow.modData[ModDataKey] = JsonSerializer.Serialize(_items);
            }
        }

        private static Item? CreateItem(StoredItem stored)
        {
            try
            {
                var item = ItemRegistry.Create(stored.ItemId, stored.Stack, stored.Quality);
                return item;
            }
            catch
            {
                return null;
            }
        }

        private static int GetQuality(Item item)
        {
            if (item is SObject obj)
                return obj.Quality;
            return 0;
        }

        /// <summary>
        /// Internal class for JSON serialization of stored items.
        /// </summary>
        private class StoredItem
        {
            public string ItemId { get; set; } = "";
            public int Stack { get; set; }
            public int Quality { get; set; }
        }
    }
}

