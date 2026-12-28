namespace Studio
{
    // Mouth pose for one vowel at full loudness, on channels every mapped model already has.
    public struct VowelShape
    {
        public float Jaw, Funnel, Pucker, Stretch;
        // Part of Stretch that is an E rather than an I. Only models with separate vowels use it.
        public float Mid;

        public VowelShape(float jaw, float funnel, float pucker, float stretch, float mid = 0)
        {
            Jaw = jaw;
            Funnel = funnel;
            Pucker = pucker;
            Stretch = stretch;
            Mid = mid;
        }

        public static readonly VowelShape Open = new VowelShape(1, 0, 0, 0);
        // Consonants and unfamiliar sounds: half open without a lip shape.
        public static readonly VowelShape Neutral = new VowelShape(.5f, 0, 0, 0);

        public void Add(VowelShape other, float weight)
        {
            Jaw += other.Jaw * weight;
            Funnel += other.Funnel * weight;
            Pucker += other.Pucker * weight;
            Stretch += other.Stretch * weight;
            Mid += other.Mid * weight;
        }
    }

    // One set per language. The order is part of the saved format, so only append.
    public sealed class VowelSet
    {
        public readonly string Id, Name;
        public readonly string[] Symbols, Examples;
        public readonly VowelShape[] Shapes;
        public int Count => Symbols.Length;

        VowelSet(string id, string name, params (string symbol, string example, VowelShape shape)[] vowels)
        {
            Id = id;
            Name = name;
            Symbols = System.Array.ConvertAll(vowels, v => v.symbol);
            Examples = System.Array.ConvertAll(vowels, v => v.example);
            Shapes = System.Array.ConvertAll(vowels, v => v.shape);
        }

        public static readonly VowelSet Mandarin = new VowelSet("zh", "中文",
            ("ㄚ", "啊", new VowelShape(1, 0, 0, 0)),
            ("ㄛ", "喔", new VowelShape(.6f, .8f, 0, 0)),
            ("ㄜ", "鵝", new VowelShape(.45f, 0, 0, .2f, .2f)),
            ("ㄝ", "耶的尾音", new VowelShape(.6f, 0, 0, .55f, .55f)),
            ("ㄧ", "衣", new VowelShape(.2f, 0, 0, .7f)),
            ("ㄨ", "屋", new VowelShape(.2f, 0, .9f, 0)),
            ("ㄩ", "淤", new VowelShape(.15f, 0, .7f, 0)));

        // The lips stay flatter for う than for the Mandarin ㄨ.
        public static readonly VowelSet Japanese = new VowelSet("ja", "日文",
            ("あ", "a", new VowelShape(.95f, 0, 0, 0)),
            ("い", "i", new VowelShape(.2f, 0, 0, .65f)),
            ("う", "u", new VowelShape(.2f, 0, .55f, 0)),
            ("え", "e", new VowelShape(.55f, 0, 0, .5f, .5f)),
            ("お", "o", new VowelShape(.55f, .75f, 0, 0)));

        // Named by everyday words, because performers may not read phonetic symbols.
        // Vowels with nearly the same mouth shape, such as bed and bad, share one entry.
        public static readonly VowelSet English = new VowelSet("en", "英文",
            ("hot", "只拉長中間，像「啊～」", new VowelShape(1, 0, 0, 0)),
            ("see", "只拉長尾音，像「衣～」", new VowelShape(.2f, 0, 0, .75f)),
            ("food", "只拉長中間，像「屋～」", new VowelShape(.2f, 0, .85f, 0)),
            ("bed", "只拉長中間，像「耶」的尾音", new VowelShape(.6f, 0, 0, .5f, .5f)),
            ("go", "只拉長尾音，像「喔～」，嘴不要縮小", new VowelShape(.6f, .8f, 0, 0)),
            ("cup", "只拉長中間，嘴放鬆，介於「啊」和「呃」之間", new VowelShape(.5f, 0, 0, 0)));

        public static readonly VowelSet[] All = { Mandarin, Japanese, English };

        // Unknown languages, such as one from a newer version, fall back to the first.
        public static VowelSet Find(string id) => System.Array.Find(All, s => s.Id == id) ?? Mandarin;
    }
}
