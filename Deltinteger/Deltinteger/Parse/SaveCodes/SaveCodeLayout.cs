#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Deltin.Deltinteger.Parse.SaveCodes;

/// <summary>
/// How a save code's values become characters, worked out when compiling: the same steps the workshop takes (see
/// SaveCodes.cs), in C#, so tests and the editor can make and check codes too.
///
/// Each value is a whole number from 0 below its span (a Boolean's span is 2). Values go into chunks, in order: a chunk
/// takes values while the product of their spans stays within 2^23 (or one value of any span, up to 2^24), so a chunk is
/// a whole number a workshop number holds exactly. In a chunk the first value is the lowest place (chunk = v0 + v1 * s0 +
/// v2 * s0 * s1 ...). A chunk becomes as many base-20 digits as its spans' product needs, the lowest first, and the
/// chunks' digits follow one another. Digits of 0 at the end are left out: the checker reads a missing digit as 0, so a
/// new player's code is short, and a value added at the end later keeps old codes working.
///
/// Before the digits go two of a check: (salt + 1 * d0 + 2 * d1 + 3 * d2 ...) % 397, written as its remainder after
/// dividing by 20 and then the rest. 397 is a prime above every weight, so one wrong character, or two side by side
/// swapped, always changes it. The salt comes from the save code's name: another save code's codes don't fit.
///
/// The characters are 23456789CFGHJMPQRVWX: no vowels (no words), and none that look like another (0 O, 1 I L, 5 S, 8 B,
/// 2 Z). A dash goes after every 4, for reading; the checker skips anything else.
/// </summary>
public sealed class SaveCodeLayout
{
    public const string Alphabet = "23456789CFGHJMPQRVWX";
    public const int Base = 20;
    /// <summary>The check's modulus: a prime, above every digit's weight.</summary>
    public const int CheckModulus = 397;
    /// <summary>A chunk takes another value while the product of their spans stays within this (2^23). Then the
    /// workshop's own test (place * span > 2^23) is exact even with 24-bit numbers: a product above 2^24 can't round down
    /// to 2^23.</summary>
    public const double ChunkLimit = 8388608;
    /// <summary>The most values one value can have (2^24): whole numbers a workshop number holds exactly.</summary>
    public const double LargestSpan = 16777216;
    /// <summary>The most characters a code can have, dashes left out: with them, a workshop string holds it (128).</summary>
    public const int MostCharacters = 100;

    /// <summary>Each value's span, in order: an array's values one after another.</summary>
    public IReadOnlyList<double> Spans { get; }
    /// <summary>Each chunk's first value and its digits.</summary>
    public IReadOnlyList<(int First, int Count, int Digits)> Chunks { get; }
    /// <summary>The digits of the values at most, without the check.</summary>
    public int DataDigits { get; }
    /// <summary>The characters of the longest code, dashes left out: the check's two and the digits.</summary>
    public int MostLength => 2 + DataDigits;
    /// <summary>The bits the values need: the sum of each span's log2.</summary>
    public double Bits => Spans.Sum(span => Math.Log2(span));

    public SaveCodeLayout(IEnumerable<double> spans)
    {
        Spans = spans.ToArray();
        var chunks = new List<(int, int, int)>();
        double place = 1;
        int first = 0;
        for (int i = 0; i <= Spans.Count; i++)
        {
            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit))
            {
                if (i > first)
                    chunks.Add((first, i - first, DigitsFor(place)));
                first = i;
                place = 1;
            }
            if (i < Spans.Count)
                place *= Spans[i];
        }
        Chunks = chunks;
        DataDigits = chunks.Sum(chunk => chunk.Item3);
    }

    /// <summary>The base-20 digits a number below the place needs: how many times the place is divided by 20, rounded
    /// up, before it is 1.</summary>
    public static int DigitsFor(double place)
    {
        int digits = 0;
        while (place > 1)
        {
            place = Math.Ceiling(place / Base);
            digits++;
        }
        return digits;
    }

    /// <summary>A code's characters with a dash after every 4.</summary>
    public static int WithDashes(int characters) => characters + Math.Max(0, (characters - 1) / 4);

    /// <summary>The salt of a save code's name: FNV-1a of its UTF-8 bytes, modulo 397. The same on every computer and in
    /// every version, unlike string.GetHashCode.</summary>
    public static int Salt(string name)
    {
        uint hash = 2166136261;
        foreach (byte character in Encoding.UTF8.GetBytes(name))
        {
            hash ^= character;
            hash *= 16777619;
        }
        return (int)(hash % CheckModulus);
    }

    /// <summary>The code of the values (each from 0 below its span), as the workshop makes it.</summary>
    public string Encode(int salt, IReadOnlyList<double> values)
    {
        var digits = new List<int>();
        double chunk = 0, place = 1;
        for (int i = 0; i <= Spans.Count; i++)
        {
            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit))
                while (place > 1)
                {
                    digits.Add((int)(chunk % Base));
                    chunk = Math.Floor(chunk / Base);
                    place = Math.Ceiling(place / Base);
                }
            if (i == Spans.Count)
                break;
            chunk += (i < values.Count ? values[i] : 0) * place;
            place *= Spans[i];
        }

        while (digits.Count > 0 && digits[^1] == 0)
            digits.RemoveAt(digits.Count - 1);

        int check = Check(salt, digits);
        digits.InsertRange(0, [check % Base, check / Base]);

        var code = new StringBuilder();
        for (int i = 0; i < digits.Count; i++)
        {
            if (i > 0 && i % 4 == 0)
                code.Append('-');
            code.Append(Alphabet[digits[i]]);
        }
        return code.ToString();
    }

    /// <summary>The values of a code, as the workshop works them out, or null when it checks the code and finds it
    /// wrong. Characters not in the alphabet (dashes, spaces) are skipped.</summary>
    public double[]? Decode(int salt, string code)
    {
        var digits = code.Select(character => Alphabet.IndexOf(character)).Where(digit => digit >= 0).ToList();
        if (digits.Count < 2 || digits.Count > MostLength)
            return null;
        if (Check(salt, digits.Skip(2).ToList()) != digits[0] + digits[1] * Base)
            return null;

        var values = new List<double>();
        int next = 2;
        foreach (var (first, count, chunkDigits) in Chunks)
        {
            double chunk = 0, digitPlace = 1;
            for (int i = 0; i < chunkDigits; i++, next++, digitPlace *= Base)
                chunk += (next < digits.Count ? digits[next] : 0) * digitPlace;
            for (int i = first; i < first + count; i++)
            {
                values.Add(chunk % Spans[i]);
                chunk = Math.Floor(chunk / Spans[i]);
            }
        }
        return values.ToArray();
    }

    /// <summary>The check of the digits after it: (salt + 1 * d0 + 2 * d1 ...) % 397.</summary>
    public static int Check(int salt, IReadOnlyList<int> digits)
    {
        long sum = salt;
        for (int i = 0; i < digits.Count; i++)
            sum += (long)(i + 1) * digits[i];
        return (int)(sum % CheckModulus);
    }

    /// <summary>A number with thousands separators, for messages: 16,777,216.</summary>
    public static string Show(double number) => number.ToString("#,0.##", CultureInfo.InvariantCulture);
}
