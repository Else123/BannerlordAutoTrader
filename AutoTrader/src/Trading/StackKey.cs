using System;
using System.Globalization;

namespace AutoTrader.Trading
{
    /// <summary>
    /// Identifies one stack of an item roster. The display name is not enough: two stacks of the same
    /// good (a plain one and a "Fine" one, or one flagged as quest item) share it. The game itself tells
    /// stacks apart by item and modifier; the quest flag is part of the key as well, so a flagged
    /// element is never mistaken for an unflagged one.
    /// </summary>
    public static class StackKey
    {
        /// <summary>
        /// Builds the key from the item's string id, the modifier's string id (null or empty for none)
        /// and the quest flag. Each id is written as its length, a colon and the id itself, so the key
        /// can be read back unambiguously whatever characters the ids contain - a separator character
        /// alone could also occur inside an id and make two different stacks collide. The quest flag
        /// is the last character.
        /// </summary>
        public static string Of(string itemStringId, string modifierStringId, bool isQuestItem)
        {
            if (itemStringId == null)
            {
                throw new ArgumentNullException(nameof(itemStringId));
            }

            string modifier = modifierStringId ?? string.Empty;
            return itemStringId.Length.ToString(CultureInfo.InvariantCulture) + ":" + itemStringId
                + modifier.Length.ToString(CultureInfo.InvariantCulture) + ":" + modifier
                + (isQuestItem ? "Q" : "-");
        }

        /// <summary>The item's string id from a key built by <see cref="Of"/>; null when the key is malformed.</summary>
        public static string ItemIdOf(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            int colon = key.IndexOf(':');
            int length;
            if (colon <= 0
                || !int.TryParse(key.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out length)
                || length > key.Length - colon - 1)
            {
                return null;
            }
            return key.Substring(colon + 1, length);
        }
    }
}
