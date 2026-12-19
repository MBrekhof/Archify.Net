namespace Archify.Net.CodeAnalysis;

// import/fingerprints.mjs. Adapted from github/codeql-action src/fingerprints.ts, commit 592d162b.
// Copyright (c) 2020 GitHub. MIT; see upstream/modules/code-analysis/import/vendor/CODEQL-LICENSE.txt.
// Hashes are match anchors, not proof of unchanged source or semantic equality.
internal static class LineFingerprints
{
    const int BlockSize = 100;
    const ulong Mod = 37;
    static readonly ulong FirstMod = FirstModulus();

    static ulong FirstModulus() { ulong value = 1; for (var i = 0; i < BlockSize; i++) value = unchecked(value * Mod); return value; }

    // line number → "hash:occurrence"
    public static Dictionary<int, string> Of(string text)
    {
        var window = new int[BlockSize];
        var lineNumbers = new int[BlockSize];
        Array.Fill(lineNumbers, -1);
        var hashes = new Dictionary<int, string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        ulong raw = 0;
        int index = 0, lineNumber = 0;
        bool lineStart = true, previousCr = false;
        void Output()
        {
            var value = raw.ToString("x");
            var count = counts[value] = counts.GetValueOrDefault(value) + 1;
            hashes[lineNumbers[index]] = $"{value}:{count}";
            lineNumbers[index] = -1;
        }
        void Update(int current)
        {
            var begin = window[index];
            window[index] = current;
            raw = unchecked(Mod * raw + (ulong)current - FirstMod * (ulong)begin);
            index = (index + 1) % BlockSize;
        }
        void Process(int value)
        {
            if (value is ' ' or '\t' || previousCr && value == '\n') { previousCr = false; return; }
            if (value == '\r') { value = '\n'; previousCr = true; } else previousCr = false;
            if (lineNumbers[index] != -1) Output();
            if (lineStart) { lineStart = false; lineNumbers[index] = ++lineNumber; }
            if (value == '\n') lineStart = true;
            Update(value);
        }
        foreach (var c in text) Process(c);
        Process(65535);
        for (var i = 0; i < BlockSize; i++) { if (lineNumbers[index] != -1) Output(); Update(0); }
        return hashes;
    }
}
