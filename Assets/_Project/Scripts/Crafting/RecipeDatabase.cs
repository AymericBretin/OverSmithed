using System.Collections.Generic;
using OverSmithed.Items;
using UnityEngine;

namespace OverSmithed.Crafting
{
    /// <summary>
    /// The list of all recipes of the game. Stations ask it what they make with an item
    /// (<see cref="TryFind(StationKind, ItemDefinition, out RecipeDefinition)"/>); order cards ask it how an item
    /// is made (<see cref="TryFindByOutput"/>). Code gets it through a serialized reference.
    /// </summary>
    [CreateAssetMenu(fileName = "RecipeDatabase", menuName = "OverSmithed/Recipe Database")]
    public class RecipeDatabase : ScriptableObject
    {
        [SerializeField] private List<RecipeDefinition> _recipes = new();

        public IReadOnlyList<RecipeDefinition> Recipes => _recipes;

        // A plain loop: there are a few dozen recipes at most, and nothing to rebuild when one is edited.

        /// <summary>
        /// "What does this station make with this item?" The first recipe when there are several (a tap station makes
        /// them as steps of one work, see <see cref="FindAll"/>). Returns false if nothing.
        /// </summary>
        public bool TryFind(StationKind station, ItemDefinition input, out RecipeDefinition recipe)
        {
            foreach (var candidate in _recipes)
            {
                if (IsUsable(candidate) && candidate.Station == station && candidate.HasSingleInput(input))
                {
                    recipe = candidate;
                    return true;
                }
            }
            recipe = null;
            return false;
        }

        /// <summary>Same question with several items (assembly table). The order of the items does not matter.</summary>
        public bool TryFind(StationKind station, IReadOnlyList<ItemDefinition> inputs, out RecipeDefinition recipe)
        {
            foreach (var candidate in _recipes)
            {
                if (IsUsable(candidate) && candidate.Station == station && candidate.HasInputs(inputs))
                {
                    recipe = candidate;
                    return true;
                }
            }
            recipe = null;
            return false;
        }

        /// <summary>
        /// True if some recipe of this station uses all of <paramref name="items"/> (maybe with more items to add).
        /// For example blade alone on a tray: yes (blade + strap = sword).
        /// </summary>
        public bool CanStillMake(StationKind station, IReadOnlyList<ItemDefinition> items)
        {
            return CanStillMake(station, items, null);
        }

        /// <summary>
        /// Same, only with the recipes <paramref name="allowed"/> accepts (for example the items of the level's menu).
        /// Null = every recipe.
        /// </summary>
        public bool CanStillMake(StationKind station, IReadOnlyList<ItemDefinition> items, System.Predicate<RecipeDefinition> allowed)
        {
            foreach (var candidate in _recipes)
            {
                if (IsUsable(candidate) && candidate.Station == station && candidate.ContainsInputs(items)
                    && (allowed == null || allowed(candidate)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Every recipe of this station that works <paramref name="input"/> alone, in the database order (the anvil
        /// turns a hot ingot into a hammer head, then an axe head, then a blade: steps of one work). Clears the list
        /// first.
        /// </summary>
        public void FindAll(StationKind station, ItemDefinition input, List<RecipeDefinition> into)
        {
            into.Clear();
            foreach (var candidate in _recipes)
            {
                if (IsUsable(candidate) && candidate.Station == station && candidate.HasSingleInput(input))
                {
                    into.Add(candidate);
                }
            }
        }

        /// <summary>
        /// True if <paramref name="part"/> is <paramref name="target"/> or is used, maybe through several steps, to make
        /// it (an axe head leads to the axe; a blade does not).
        /// </summary>
        public bool LeadsTo(ItemDefinition part, ItemDefinition target)
        {
            return LeadsTo(part, target, 0);
        }

        private bool LeadsTo(ItemDefinition part, ItemDefinition target, int depth)
        {
            if (part == null || target == null || depth > 10)
            {
                return false;
            }
            if (part == target)
            {
                return true;
            }
            if (!TryFindByOutput(target, out var recipe))
            {
                return false;
            }
            foreach (var input in recipe.Inputs)
            {
                if (LeadsTo(part, input, depth + 1))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>"How is this item made?" Returns false for items that are not made (raw materials).</summary>
        public bool TryFindByOutput(ItemDefinition output, out RecipeDefinition recipe)
        {
            foreach (var candidate in _recipes)
            {
                if (IsUsable(candidate) && candidate.Output == output)
                {
                    recipe = candidate;
                    return true;
                }
            }
            recipe = null;
            return false;
        }

        /// <summary>
        /// "How much work is this item?" <paramref name="materials"/> = raw materials to take from the crates,
        /// <paramref name="steps"/> = uses of a work station (furnace, anvil, workbench...). Joining parts on a forge
        /// tray is not counted: every order ends with it. Sword = 2 materials (ore, wood) + 3 steps = 5 of work.
        /// Used to rank the orders from simple to long (CR-16).
        /// </summary>
        public int CountWork(ItemDefinition item, out int materials, out int steps)
        {
            materials = 0;
            steps = 0;
            CountWork(item, 0, ref materials, ref steps);
            return materials + steps;
        }

        private void CountWork(ItemDefinition item, int depth, ref int materials, ref int steps)
        {
            // A raw material (no recipe makes it). The depth limit stops a broken loop.
            if (item == null || depth > 10 || !TryFindByOutput(item, out var recipe))
            {
                materials++;
                return;
            }
            if (recipe.Station != StationKind.Tray)
            {
                steps++;
            }
            foreach (var input in recipe.Inputs)
            {
                CountWork(input, depth + 1, ref materials, ref steps);
            }
        }

        // A work station makes every recipe of one item as steps of one work: never more than MaxStepsPerItem, and
        // never two steps with the same number of strikes (one would hide the other).
        private void WarnAboutSteps()
        {
            var steps = new Dictionary<(StationKind, ItemDefinition), List<RecipeDefinition>>();
            foreach (var recipe in _recipes)
            {
                if (!IsUsable(recipe) || recipe.Station == StationKind.Tray || recipe.Inputs.Count != 1)
                {
                    continue;
                }
                var key = (recipe.Station, recipe.Inputs[0]);
                if (!steps.TryGetValue(key, out var list))
                {
                    steps[key] = list = new List<RecipeDefinition>();
                }
                list.Add(recipe);
            }
            foreach (var pair in steps)
            {
                var list = pair.Value;
                if (list.Count > MaxStepsPerItem)
                {
                    Debug.LogWarning($"[RecipeDatabase] {pair.Key.Item2.name} has {list.Count} recipes on the " +
                                     $"{pair.Key.Item1}: {MaxStepsPerItem} steps at most (the bar gets too heavy).", this);
                }
                for (var i = 0; i < list.Count; i++)
                {
                    for (var j = 0; j < i; j++)
                    {
                        if (list[i].Strikes == list[j].Strikes)
                        {
                            Debug.LogWarning($"[RecipeDatabase] '{list[i].name}' and '{list[j].name}' are steps of " +
                                             $"{pair.Key.Item2.name} on the {pair.Key.Item1} with the same strikes " +
                                             $"({list[i].Strikes}): give each step its own number.", list[i]);
                        }
                    }
                }
            }
        }

        private static bool IsUsable(RecipeDefinition recipe)
        {
            return recipe != null && recipe.FindProblem() == null;
        }

#if UNITY_EDITOR
        /// <summary>Most steps a station may make from one item (Aymeric's rule: 3, the bar stays easy to read).</summary>
        public const int MaxStepsPerItem = 3;

        private void OnValidate()
        {
            WarnAboutSteps();
            for (var i = 0; i < _recipes.Count; i++)
            {
                var recipe = _recipes[i];
                if (recipe == null)
                {
                    Debug.LogWarning($"[RecipeDatabase] Entry {i} is empty.", this);
                    continue;
                }
                var problem = recipe.FindProblem();
                if (problem != null)
                {
                    Debug.LogWarning($"[RecipeDatabase] '{recipe.name}' {problem}: it is ignored.", recipe);
                    continue;
                }
                for (var j = 0; j < i; j++)
                {
                    var other = _recipes[j];
                    if (other == null || other.FindProblem() != null)
                    {
                        continue;
                    }
                    if (other == recipe)
                    {
                        Debug.LogWarning($"[RecipeDatabase] '{recipe.name}' is in the list twice.", recipe);
                    }
                    // Same items on a work station = steps of one work (hot ingot on the anvil: hammer head, axe
                    // head, blade). On a forge tray the parts must say which item they make: only one.
                    else if (other.Station == recipe.Station && recipe.Station == StationKind.Tray
                             && other.HasInputs(recipe.Inputs))
                    {
                        Debug.LogWarning($"[RecipeDatabase] '{recipe.name}' and '{other.name}' use the same items " +
                                         $"on the same station: only '{other.name}' is used.", recipe);
                    }
                    else if (other.Output == recipe.Output)
                    {
                        Debug.LogWarning($"[RecipeDatabase] '{recipe.name}' and '{other.name}' make the same item: " +
                                         $"order cards show '{other.name}'.", recipe);
                    }
                }
            }
        }
#endif
    }
}
