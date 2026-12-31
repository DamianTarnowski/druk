using System.Globalization;
using System.Text;
using Druk.Pdf;

namespace Druk.Docx;

/// <summary>
/// Changes of whole paragraphs. A paragraph comes or goes with the mark at its end, and that mark also holds what it is like. When the mark goes, what is left of the
/// paragraph joins the next one. So the last paragraph before a table or before the end can never go: its text would, but an empty one would stay there with its number.
/// Word itself therefore tracks the mark of the paragraph before it, and here that is done as soon as it is known what follows.
/// </summary>
internal sealed partial class Flow
{
    /// <summary>A paragraph, and where in the file its parts are.</summary>
    /// <param name="Change">What has happened to it as a whole.</param>
    /// <param name="Start">Before it.</param>
    /// <param name="Look">Where begins what it is like.</param>
    /// <param name="Letters">Where begin the letters of its mark, if there is anything to say about them.</param>
    /// <param name="Mark">Where among them the change begins.</param>
    /// <param name="Rest">Where it ends.</param>
    /// <param name="Section">Behind the letters, where the settings of a section may stand.</param>
    /// <param name="Text">Where the text begins.</param>
    private sealed record Ending(TextChange? Change, int Start, int Look, int Letters, int Mark, int Rest, int Section, int Text)
    {
        /// <summary>Behind the text.</summary>
        public int Close { get; set; }
    }

    // The paragraphs since the last table or the beginning, as far as they matter: the last one that stays, then the end of those that changed one way, and the first and
    // the last of those behind them that changed the other way.
    private Ending? _staying, _other, _first, _final;
    private Ending? _written; // the one whose text is being written
    private TextChange? _table; // what has happened to the last table

    private void Ended()
    {
        if (_written is not { } one) return;
        one.Close = part.Here();
        _written = null;
        if (one.Change is null) (_staying, _other, _first, _final) = (one, null, null, null);
        else if (_final?.Change is { } before && before.Kind == one.Change.Kind) _final = one;
        else (_other, _first, _final) = (_final, one, one);
    }

    /// <summary>What comes now is a table, or nothing more.</summary>
    /// <param name="end">Whether a paragraph has to stay there in any case. One does not when what comes, or the cell it stands in, goes along with it.</param>
    private void Settle(bool end)
    {
        var (staying, other, first, final) = (_staying, _other, _first, _final);
        (_staying, _other, _first, _final) = (null, null, null, null);
        if (first is null || final?.Change is not { } change) return;
        var came = change.Kind == ChangeKind.Inserted;
        if (other is not null)
        {
            // The last that went and the first that came stand in one paragraph, one behind the other, and share its mark.
            var one = ReferenceEquals(first, final);
            part.Put(other.Start, other.Text, one ? Last(came ? final : other, came ? other : final) : Look(first, Slice(first.Mark, first.Rest)));
            part.Put(other.Close, first.Text, []);
            if (!one) part.Put(final.Start, final.Text, Last(came ? final : other, came ? other : final));
            byte[] Last(Ending now, Ending then) => Look(final, [], now, then, Slice(other.Mark, other.Rest));
        }
        else if (staying is not null)
        {
            part.Put(staying.Start, staying.Text, Look(staying, Slice(final.Mark, final.Rest)));
            part.Put(final.Start, final.Text, Look(final, [], came ? final : staying, came ? staying : final, Slice(final.Mark, final.Rest)));
        }
        else if (end) part.Put(final.Start, final.Text, came ? Look(final, [], final, null, Slice(final.Mark, final.Rest), gone: true) : Look(final, [], null, final, Slice(final.Mark, final.Rest), gone: true));
    }

    /// <summary>What an empty paragraph is like that is there only because a file has to end with one, as <see cref="Fill"/> writes it.</summary>
    private static ReadOnlySpan<byte> Nothing => "<w:spacing w:after=\"0\" w:line=\"1\" w:lineRule=\"exact\" />"u8;

    private ReadOnlySpan<byte> Slice(int from, int to) => part.Written[from..to];

    /// <summary>The beginning of a paragraph anew.</summary>
    /// <param name="one">The paragraph.</param>
    /// <param name="mark">What happens to its mark.</param>
    /// <param name="now">Another one that it is to be like.</param>
    /// <param name="then">The one it was like before.</param>
    /// <param name="signed">A change that says who has made it so.</param>
    /// <param name="gone">Whether the one that is not given is no paragraph at all: nothing can take this one away, so it has to become as small as can be.</param>
    private byte[] Look(Ending one, ReadOnlySpan<byte> mark, Ending? now = null, Ending? then = null, ReadOnlySpan<byte> signed = default, bool gone = false)
    {
        var made = new ByteWriter(256);
        var look = now is not null ? Slice(now.Look, now.Letters) : gone ? Nothing : Slice(one.Look, one.Letters);
        var old = then is not null ? Slice(then.Look, then.Letters) : gone ? Nothing : look;
        made.Bytes("<w:p><w:pPr>"u8).Bytes(look);
        var letters = one.Section > one.Letters ? Slice(one.Rest, one.Section) : "</w:rPr>"u8;
        if (mark.Length > 0 || one.Section > one.Letters && !letters.SequenceEqual("</w:rPr>"u8)) made.Bytes("<w:rPr>"u8).Bytes(mark).Bytes(letters);
        made.Bytes(Slice(one.Section, Math.Max(one.Section, one.Text - "</w:pPr>".Length)));
        if (!Same(old, look))
        {
            // <w:ins w:id="1" w:author="..." /> with a number of its own
            var said = Encoding.UTF8.GetString(signed);
            var number = said.IndexOf('"') + 1;
            made.Bytes(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"<w:pPrChange w:id=\"{shared.Next()}{said[said.IndexOf('"', number)..^2].TrimEnd()}><w:pPr>"))).Bytes(old).Bytes("</w:pPr></w:pPrChange>"u8);
        }
        return made.Bytes("</w:pPr>"u8).ToArray();
    }

    /// <summary>Whether two paragraphs are alike but for the room around them, which follows from what stands beside them and is no change that anybody has made.</summary>
    private static bool Same(ReadOnlySpan<byte> one, ReadOnlySpan<byte> other)
    {
        return Bare(one).AsSpan().SequenceEqual(Bare(other));

        static byte[] Bare(ReadOnlySpan<byte> look)
        {
            var from = look.IndexOf("<w:spacing "u8);
            if (from < 0) return look.ToArray();
            var end = from + look[from..].IndexOf((byte)'>') + 1;
            return look[from..end].IndexOf("w:line="u8) >= 0 ? look.ToArray() : [.. look[..from], .. look[end..]]; // the height of its lines is something else
        }
    }
}
