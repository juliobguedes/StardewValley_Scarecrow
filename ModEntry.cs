using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace ScarecrowCollector
{
    /// <summary>The mod entry point.</summary>
    public class ModEntry : Mod
    {
        // Scarecrow item IDs
        private static readonly HashSet<string> ScarecrowIds = new()
        {
            "8",           // Regular Scarecrow
            "DeluxeScarecrow", // Deluxe Scarecrow
            "110", "113", "126", "136", "137", "138", "139", "140" // Rarecrows 1-8
        };

        // Rarecrow IDs for crafting recipes
        private static readonly string[] RarecrowIds = { "110", "113", "126", "136", "137", "138", "139", "140" };

        // Currently open scarecrow for the chest menu
        private SObject? _currentScarecrow;
        private ScarecrowInventory? _currentInventory;

        /// <summary>The mod entry point.</summary>
        public override void Entry(IModHelper helper)
        {
            helper.Events.GameLoop.DayStarted += OnDayStarted;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.Display.MenuChanged += OnMenuChanged;
            helper.Events.Content.AssetRequested += OnAssetRequested;

            Monitor.Log("Scarecrow Collector loaded!", LogLevel.Info);
        }

        /// <summary>Patches crafting recipes to add Deluxe Rarecrow recipes.</summary>
        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Data/CraftingRecipes"))
            {
                e.Edit(asset =>
                {
                    var data = asset.AsDictionary<string, string>().Data;

                    // Add recipes for each rarecrow -> deluxe scarecrow
                    // Format: "ingredients/unused/output/bigCraftable/condition"
                    // Ingredients format: "itemId quantity itemId quantity..."
                    string[] rarecrowNames = {
                        "Deluxe Rarecrow (Turnip)",
                        "Deluxe Rarecrow (Alien)",
                        "Deluxe Rarecrow (Snowman)",
                        "Deluxe Rarecrow (Dwarf)",
                        "Deluxe Rarecrow (Witch)",
                        "Deluxe Rarecrow (Raccoon)",
                        "Deluxe Rarecrow (Creepy)",
                        "Deluxe Rarecrow (Tribal)"
                    };

                    for (int i = 0; i < RarecrowIds.Length; i++)
                    {
                        string rarecrowId = RarecrowIds[i];
                        string recipeName = rarecrowNames[i];
                        // Recipe: 1x Rarecrow (big craftable) + 2x Iridium Bar (337) = Deluxe Scarecrow
                        // For big craftables in ingredients, prefix with (BC)
                        string recipe = $"(BC){rarecrowId} 1 337 2/Home/DeluxeScarecrow/true/Farming 10";
                        data[recipeName] = recipe;
                    }
                });
            }
        }

        /// <summary>Handles collection of crops and forage at 6:00 AM when player wakes up.</summary>
        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            if (!Context.IsMainPlayer)
                return;

            int totalCollected = 0;

            // Iterate through all locations (in SDV 1.6, Game1.locations includes building interiors)
            foreach (var location in Game1.locations)
            {
                totalCollected += CollectFromLocation(location);
            }

            if (totalCollected > 0)
            {
                Monitor.Log($"Scarecrows collected {totalCollected} items!", LogLevel.Info);
            }
        }

        /// <summary>Collects items from all scarecrows in a location.</summary>
        private int CollectFromLocation(GameLocation location)
        {
            int collected = 0;

            // Find all scarecrows in this location
            var scarecrows = location.Objects.Values
                .Where(obj => obj.bigCraftable.Value && IsScarecrow(obj))
                .ToList();

            foreach (var scarecrow in scarecrows)
            {
                collected += CollectForScarecrow(location, scarecrow);
            }

            return collected;
        }

        /// <summary>Collects crops and forage within a scarecrow's radius.</summary>
        private int CollectForScarecrow(GameLocation location, SObject scarecrow)
        {
            int radius = GetScarecrowRadius(scarecrow);
            var inventory = new ScarecrowInventory(scarecrow);
            int collected = 0;

            Vector2 scarecrowTile = scarecrow.TileLocation;

            // Scan all tiles within radius
            for (int x = (int)scarecrowTile.X - radius; x <= (int)scarecrowTile.X + radius; x++)
            {
                for (int y = (int)scarecrowTile.Y - radius; y <= (int)scarecrowTile.Y + radius; y++)
                {
                    Vector2 tile = new Vector2(x, y);

                    // Check if within circular radius
                    if (Vector2.Distance(scarecrowTile, tile) > radius)
                        continue;

                    // Collect crops from HoeDirt
                    collected += TryHarvestCrop(location, tile, inventory);

                    // Collect forage items
                    collected += TryCollectForage(location, tile, inventory);
                }
            }

            return collected;
        }

        /// <summary>Tries to harvest a crop at the given tile.</summary>
        private int TryHarvestCrop(GameLocation location, Vector2 tile, ScarecrowInventory inventory)
        {
            if (!location.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature))
                return 0;

            if (feature is not HoeDirt dirt || dirt.crop == null)
                return 0;

            var crop = dirt.crop;

            // Get crop data from the game's data files
            CropData? cropData = null;
            if (!string.IsNullOrEmpty(crop.netSeedIndex.Value))
            {
                Game1.cropData.TryGetValue(crop.netSeedIndex.Value, out cropData);
            }

            // Check if crop is ready to harvest:
            // - For regrowable crops that have been harvested before: fullyGrown is true and dayOfCurrentPhase <= 0
            // - For crops that haven't been harvested yet: currentPhase is at final phase and dayOfCurrentPhase <= 0
            bool isReadyToHarvest = false;
            int totalPhases = crop.phaseDays.Count;

            if (crop.fullyGrown.Value)
            {
                // Regrowable crop that's regrown, or crop at final stage
                isReadyToHarvest = crop.dayOfCurrentPhase.Value <= 0;
            }
            else if (crop.currentPhase.Value >= totalPhases - 1)
            {
                // Non-regrowable crop at final phase
                isReadyToHarvest = crop.dayOfCurrentPhase.Value <= 0;
            }

            if (!isReadyToHarvest)
                return 0;

            // Get the harvest item
            string? harvestItemId = crop.indexOfHarvest.Value;
            if (string.IsNullOrEmpty(harvestItemId))
                return 0;

            // Calculate harvest amount
            int harvestAmount = 1;
            
            // Check for extra crops based on crop data
            Random random = Utility.CreateDaySaveRandom(tile.X * 7, tile.Y * 11);
            
            if (cropData != null)
            {
                int minHarvest = cropData.HarvestMinStack;
                int maxHarvest = cropData.HarvestMaxStack;
                
                if (minHarvest > 1 || maxHarvest > 1)
                {
                    harvestAmount = random.Next(minHarvest, Math.Max(minHarvest, maxHarvest + 1));
                }

                // Extra harvest chance increase per farming level
                if (cropData.HarvestMaxIncreasePerFarmingLevel > 0)
                {
                    harvestAmount += (int)(Game1.player.FarmingLevel * cropData.HarvestMaxIncreasePerFarmingLevel);
                }
            }

            // Determine quality
            int quality = 0;
            double qualityChance = random.NextDouble();
            int farmingLevel = Game1.player.FarmingLevel;
            
            if (qualityChance < farmingLevel / 30.0)
                quality = 4; // Iridium
            else if (qualityChance < farmingLevel / 15.0)
                quality = 2; // Gold
            else if (qualityChance < farmingLevel / 5.0)
                quality = 1; // Silver

            // Create and add the harvested item
            var item = ItemRegistry.Create(harvestItemId, harvestAmount, quality);
            if (item != null)
            {
                inventory.AddItem(item);

                // Handle regrowth or remove crop
                if (cropData != null && cropData.RegrowDays > 0)
                {
                    crop.dayOfCurrentPhase.Value = cropData.RegrowDays;
                    crop.fullyGrown.Value = true;
                }
                else
                {
                    // Non-regrowable crop - remove it
                    dirt.crop = null;
                }

                return harvestAmount;
            }

            return 0;
        }

        /// <summary>Tries to collect a forage item at the given tile.</summary>
        private int TryCollectForage(GameLocation location, Vector2 tile, ScarecrowInventory inventory)
        {
            if (!location.Objects.TryGetValue(tile, out SObject? obj))
                return 0;

            // Skip if it's a scarecrow or other big craftable
            if (obj.bigCraftable.Value)
                return 0;

            // Check if it's forage
            if (!obj.isForage())
                return 0;

            // Collect the forage item
            int quality = obj.Quality;
            
            // Botanist profession gives iridium quality forage
            if (Game1.player.professions.Contains(Farmer.botanist))
                quality = 4;

            var item = ItemRegistry.Create(obj.ItemId, 1, quality);
            if (item != null)
            {
                inventory.AddItem(item);
                location.Objects.Remove(tile);

                // Grant foraging experience
                Game1.player.gainExperience(Farmer.foragingSkill, 7);

                return 1;
            }

            return 0;
        }

        /// <summary>Handles right-click on scarecrows to open inventory.</summary>
        private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
        {
            // Only handle in-game right clicks
            if (!Context.IsWorldReady || !Context.IsPlayerFree)
                return;

            if (!e.Button.IsActionButton())
                return;

            // Get the tile being clicked
            Vector2 tile = e.Cursor.GrabTile;
            var location = Game1.currentLocation;

            // Check if there's a scarecrow at this tile
            if (!location.Objects.TryGetValue(tile, out SObject? obj))
                return;

            if (!obj.bigCraftable.Value || !IsScarecrow(obj))
                return;

            // Suppress the default scarecrow action
            Helper.Input.Suppress(e.Button);

            // Open the scarecrow inventory
            OpenScarecrowChest(obj);
        }

        /// <summary>Opens the chest UI for a scarecrow.</summary>
        private void OpenScarecrowChest(SObject scarecrow)
        {
            _currentScarecrow = scarecrow;
            _currentInventory = new ScarecrowInventory(scarecrow);

            // Create item list for the menu (max 36 slots like a chest)
            var items = _currentInventory.GetItems();
            var inventory = new List<Item>(Enumerable.Repeat<Item>(null!, 36));
            
            for (int i = 0; i < Math.Min(items.Count, 36); i++)
            {
                inventory[i] = items[i];
            }

            // Create the chest menu (read-only - player can only take items, not add)
            var menu = new ItemGrabMenu(
                inventory,
                reverseGrab: false,
                showReceivingMenu: true,
                highlightFunction: InventoryMenu.highlightAllItems,
                behaviorOnItemSelectFunction: null,
                message: null,
                behaviorOnItemGrab: OnItemGrab,
                snapToBottom: false,
                canBeExitedWithKey: true,
                playRightClickSound: false,
                allowRightClick: true,
                showOrganizeButton: false, // Disable organize button since it's read-only
                source: ItemGrabMenu.source_chest,
                sourceItem: null,
                whichSpecialButton: -1,
                context: null
            );

            // Set highlight functions separately for each menu:
            // - Player inventory (bottom): grayed out, can't add items
            // - Chest items (top): highlighted, can grab items
            menu.inventory.highlightMethod = item => false;
            menu.ItemsToGrabMenu.highlightMethod = InventoryMenu.highlightAllItems;

            menu.exitFunction = OnChestMenuClosed;
            
            Game1.activeClickableMenu = menu;
            Game1.playSound("openChest");
        }

        /// <summary>Called when an item is grabbed from the scarecrow chest.</summary>
        private void OnItemGrab(Item item, Farmer who)
        {
            // Update the stored inventory immediately when items are taken
            if (_currentInventory != null && Game1.activeClickableMenu is ItemGrabMenu menu)
            {
                var remainingItems = menu.ItemsToGrabMenu.actualInventory
                    .Where(i => i != null)
                    .ToList();
                
                _currentInventory.SetItems(remainingItems);
            }
        }

        /// <summary>Called when the chest menu is closed.</summary>
        private void OnChestMenuClosed()
        {
            if (_currentScarecrow == null || _currentInventory == null)
                return;

            // Get remaining items from the menu
            if (Game1.activeClickableMenu is ItemGrabMenu menu)
            {
                var remainingItems = menu.ItemsToGrabMenu.actualInventory
                    .Where(item => item != null)
                    .ToList();
                
                _currentInventory.SetItems(remainingItems);
            }

            _currentScarecrow = null;
            _currentInventory = null;
        }

        /// <summary>Handles menu changes to save inventory when chest closes.</summary>
        private void OnMenuChanged(object? sender, MenuChangedEventArgs e)
        {
            // If we were showing a chest menu and now it's closed
            if (e.OldMenu is ItemGrabMenu oldMenu && _currentScarecrow != null && _currentInventory != null)
            {
                var remainingItems = oldMenu.ItemsToGrabMenu.actualInventory
                    .Where(item => item != null)
                    .ToList();
                
                _currentInventory.SetItems(remainingItems);
                
                _currentScarecrow = null;
                _currentInventory = null;
            }
        }

        /// <summary>Checks if an object is a scarecrow.</summary>
        private static bool IsScarecrow(SObject obj)
        {
            if (ScarecrowIds.Contains(obj.ItemId))
                return true;

            // Also check the object's name as fallback
            string name = obj.Name?.ToLower() ?? "";
            return name.Contains("scarecrow") || name.Contains("rarecrow");
        }

        /// <summary>Gets the protection radius of a scarecrow.</summary>
        private static int GetScarecrowRadius(SObject scarecrow)
        {
            // Deluxe Scarecrow has larger radius
            if (scarecrow.ItemId == "DeluxeScarecrow")
                return 17;

            // Regular scarecrows and rarecrows have 8 tile radius
            return 8;
        }
    }
}
