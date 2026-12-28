using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Studio.Validation
{
    public enum PartGroup { Clothes, Items, Other, Hair, Body }

    // Sorts the objects of a model by their names.
    public static class PartGroups
    {
        static readonly Dictionary<string, PartGroup> Words = new Dictionary<string, PartGroup>();

        // These only say what the heading says as well. "Glove_Left" needs its first word.
        static readonly HashSet<string> General = new HashSet<string>
            { "outfit", "outfits", "cloth", "clothes", "clothing", "costume", "wear", "item", "items", "acc", "accessory", "accessories", "hair" };

        static PartGroups()
        {
            void Learn(PartGroup group, string words)
            {
                foreach (var word in words.Split(' ')) Words[word] = group;
            }
            Learn(PartGroup.Clothes, "outfit outfits cloth clothes clothing costume wear underwear shirt shirts tshirt skirt pants " +
                "shorts sock socks stocking stockings tights dress jacket coat vest cardigan hoodie sweater bra tops onepiece " +
                "swimsuit sleeve sleeves uniform suit bodysuit jeans trousers leggings blouse robe kimono bikini panties corset cape " +
                "blazer sweatshirt swimwear camisole apron bloomers pajamas innerwear inner garter");
            Learn(PartGroup.Items, "item items acc accessory accessories glasses bag boots boot shoe shoes heels sandals hat cap " +
                "ribbon necktie tie necklace choker earring earrings piercing ring bracelet belt glove gloves mask headphone " +
                "headphones headset hairpin hairband hairclip headband headdress sneaker sneakers sunglasses goggles scarf backpack " +
                "pouch watch anklet harness chain badge");
            Learn(PartGroup.Hair, "hair bangs ponytail twintail ahoge ear ears tail tails twintails pigtail braid braids");
            Learn(PartGroup.Body, "body face head skin eye eyes teeth tongue nail nails eyelash eyelashes eyebrow eyebrows");
        }

        public static bool Knows(string word) => Words.ContainsKey(word);

        // The first known word decides, so "Item_BodyBag" is an item. Unknown names are not guessed.
        // Two words may form one, as in "EarRing". The body gives way, since "Head_Ribbon" is no head.
        public static PartGroup Of(string name, out string label)
        {
            label = name;
            var found = Regex.Matches(name, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])");
            var result = PartGroup.Other;
            for (int i = 0; i < found.Count; i++)
            {
                var word = found[i].Value.ToLowerInvariant();
                if ((i + 1 == found.Count || !Words.TryGetValue(word + found[i + 1].Value.ToLowerInvariant(), out var group)) &&
                    !Words.TryGetValue(word, out group)) continue;
                if (result == PartGroup.Body && group != PartGroup.Clothes && group != PartGroup.Items) continue;
                result = group;
                // "Outfit_Vest" reads better as "Vest" below its heading.
                if (i == 0 && General.Contains(word) && name.StartsWith(found[0].Value + "_") && name.Length > found[0].Length + 1)
                    label = name.Substring(found[0].Length + 1);
                if (group != PartGroup.Body) break;
            }
            return result;
        }
    }
}
