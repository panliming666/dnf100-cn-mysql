using System.Text;

internal sealed class GmCatalogTextSearch
{
    private readonly string text;
    private readonly string[] words;
    private readonly string digits;
    private readonly bool number;
    private readonly string? initials;
    private readonly int[] prefix;

    // The argument has already been normalized and checked by the caller.
    internal GmCatalogTextSearch(string text)
    {
        this.text = text;
        words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        digits = text.TrimStart('#');
        number = digits.Length > 0 && digits.All(char.IsAsciiDigit);
        initials = text.Length >= 2 && text.All(char.IsAsciiLetter) ? text.ToUpperInvariant() : null;
        prefix = new int[initials?.Length ?? 0];
        if(initials == null) return;
        for(int i = 1, n = 0; i < initials.Length; i++)
        {
            while(n > 0 && initials[i] != initials[n]) n = prefix[n - 1];
            if(initials[i] == initials[n]) n++;
            prefix[i] = n;
        }
    }

    internal int Rank(int id, string name)
    {
        if(number)
        {
            string n = id.ToString();
            if(n == digits) return 0;
            if(n.StartsWith(digits, StringComparison.Ordinal)) return 1;
        }
        if(string.Equals(name, text, StringComparison.OrdinalIgnoreCase)) return 2;
        if(name.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 3;
        if(words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))) return 4;
        return initials == null ? -1 : RankInitials(name, initials);
    }

    // GB2312 一级汉字按字母次序排列；不对二级字或扩展字推断读音。
    private static readonly Lazy<Dictionary<char, char>> Han = new(BuildHan);

    private static Dictionary<char, char> BuildHan()
    {
        // GB2312 一级区各组的首码，以 CP936 的严格解码验证字符。
        int[] boundaries = [0xB0A1, 0xB0C5, 0xB2C1, 0xB4EE, 0xB6EA, 0xB7A2,
            0xB8C1, 0xB9FE, 0xBBF7, 0xBFA6, 0xC0AC, 0xC2E8, 0xC4C3, 0xC5B6,
            0xC5BE, 0xC6DA, 0xC8BB, 0xC8F6, 0xCBFA, 0xCDDA, 0xCEF4, 0xD1B9, 0xD4D1];
        const string groups = "ABCDEFGHJKLMNOPQRSTWXYZ";
        Encoding? encoding = CodePagesEncodingProvider.Instance.GetEncoding(936,
            EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var map = new Dictionary<char, char>();
        if(encoding == null) return map;
        var bytes = new byte[2];
        int group = 0;
        try
        {
            for(int row = 0xB0; row <= 0xD7; row++)
            for(int col = 0xA1; col <= (row == 0xD7 ? 0xF9 : 0xFE); col++)
            {
                int code = (row << 8) | col;
                if(group + 1 < boundaries.Length && code == boundaries[group + 1]) group++;
                bytes[0] = (byte)row;
                bytes[1] = (byte)col;
                string decoded = encoding.GetString(bytes);
                if(decoded.Length != 1 || decoded[0] is < '\u4e00' or > '\u9fff' ||
                    !map.TryAdd(decoded[0], groups[group])) return new();
            }
        }
        catch(DecoderFallbackException) { return new(); }
        return map.Count == 3755 && group == groups.Length - 1 ? map : new();
    }

    private int RankInitials(string name, string query)
    {
        int matched = 0, consumed = 0;
        bool prefixAtStart = false;
        for(int i = 0; i < name.Length; i++)
        {
            char c = name[i], token;
            if(char.IsAsciiLetter(c))
            {
                if(i > 0 && char.IsAsciiLetter(name[i - 1]) &&
                    !(char.IsAsciiLetterLower(name[i - 1]) && char.IsAsciiLetterUpper(c))) continue;
                token = char.ToUpperInvariant(c);
            }
            else if(char.IsWhiteSpace(c) || char.IsPunctuation(c)) continue;
            else if(!Han.Value.TryGetValue(c, out token)) token = '\0';
            // Count original leading skipped characters as non-prefix; a hard
            // break has no matching token, so it cannot join runs.
            if(consumed == 0) prefixAtStart = i == 0;
            consumed++;
            while(matched > 0 && token != query[matched]) matched = prefix[matched - 1];
            if(token == query[matched]) matched++;
            if(matched == query.Length)
                return prefixAtStart && consumed == query.Length ? 5 : 6;
        }
        return -1;
    }
}
