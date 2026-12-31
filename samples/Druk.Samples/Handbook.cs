using Druk.Fonts;
using static Druk.Units;

namespace Druk.Samples;

/// <summary>
/// A handbook: numbered headings that the text, the list of contents and the tops of pages all speak of, notes at the foot of the page, questions in two columns, a
/// price list and lines to sign on.
/// </summary>
public static class Handbook
{
    private static readonly Colour Ink = Colour.Hex("#1F3A5F"), Pale = Colour.Hex("#EEF2F7"), Soft = Colour.Grey(100), Red = Colour.Hex("#A8321E");

    public static Document Make()
    {
        var steel = new Footnote("On hard steel a quarter of a millimetre is enough. Hard bars have a red end.");
        return new()
        {
            Font = Liberation.Serif,
            Title = "Workshop handbook",
            Language = "en-GB",
            Style = new() { Size = 10.5, LineHeight = 1.22, Hyphenation = Hyphenations.EnglishBritish },
            Headings = [new() { Font = Liberation.Sans, Size = 17, Bold = true, Colour = Ink }, new() { Font = Liberation.Sans, Size = 11.5, Bold = true, Colour = Ink }],
            HeadingNumbers = ["{1}", "{1}.{2}"],
            NoteStyle = new() { Size = 8.5, LineHeight = 1.15 },
            Gap = 7,
            Page = new()
            {
                Margins = new(Mm(30), Mm(20)),
                Gap = 18,
                Header = new Column(new Paragraph("Workshop handbook", new Leader(' '), new RunningTitle()), new Rule(new(0.5, Ink))) { Gap = 4, Style = new() { Font = Liberation.Sans, Size = 8, Colour = Soft } },
                Footer = new Paragraph(new PageNumber()) { Align = Align.Centre, Style = new() { Font = Liberation.Sans, Size = 8.5, Colour = Soft } },
                FirstHeader = new Column(),
                FirstFooter = new Paragraph("Third edition, spring 2026") { Style = new() { Font = Liberation.Sans, Size = 8.5, Colour = Soft } },
            },
            Body =
            [
                new Spacer(Mm(24)),
                new Paragraph("Workshop\nhandbook") { Style = new() { Font = Liberation.Sans, Size = 38, Bold = true, Colour = Ink, LineHeight = 1 } },
                new Rule(new(2.5, Red)) { Width = Mm(24), SpaceBefore = 6 },
                new Paragraph("How we look after the machines, the people and the paperwork") { Style = new() { Size = 14, Italic = true, Colour = Soft }, SpaceBefore = 4, SpaceAfter = Mm(26) },
                new Heading(2, "Contents") { Bookmark = false, Numbered = false },
                new Contents { Styles = [new() { Font = Liberation.Sans, Size = 10, Bold = true }, new() { Colour = Colour.Grey(60) }], Gap = 4, Indent = 16 },

                new PageBreak(),
                Chapter("Before you start", "start") with { SpaceBefore = 0 },
                Text("Everybody who works here has read this handbook and signed the last page of it, which is ", Page("sign"), ". It is short on purpose. What a machine needs in detail stands in the book that came with it, and those books are on the shelf beside the door, not in anybody’s drawer."),
                Section("What to wear", "wear"),
                Text("Goggles, always, also for a cut that takes two seconds. Gloves only at machines without turning parts. Long hair goes under a cap, and rings and watches stay in the locker."),
                Section("Whom to ask", "ask"),
                Text("The person on duty has a yellow badge. When nobody has one, stop the machine and wait.", new Footnote("Nobody has ever been told off for waiting. The names for the week hang on the door on Monday morning."), " A question costs a minute, and a new spindle costs a month."),
                Section("Every morning", "morning"),
                "Whoever unlocks the workshop goes round before the first machine is switched on:",
                new List("Press each red button once, and see that the machine stays dead until you pull it out again.", "Look at the oil in the lathe. It stands between the two marks, and it is clear.", "Empty the tray under the saw. Dust that lies there over a weekend is damp on Monday and hard on Tuesday.", "Write the date and your initials in the book by the door.") { Marker = List.Numbers, Gap = 4 },

                Chapter("Machines", "machines"),
                Section("The lathe", "lathe"),
                Text("Switch it on only when the guard is down. The first cut is never deeper than half a millimetre,", steel, " and the key is out of the chuck before your other hand goes near the switch. Measure when the work stands still. Chips are swept away with the brush that hangs on the left, never with a hand and never with compressed air."),
                Section("The saw", "saw"),
                Text("Read ", Number("wear"), " once more before you touch it. The blade needs a minute to reach its speed, and it goes on turning for half a minute after you have switched it off."),
                new Frame(new Paragraph(new Text("Never reach over the blade. ", TextStyle.Strong), "Not for an offcut, not for a pencil, and not when it seems to stand still. Walk round the table.")) { LeftBar = new(3, Red), Background = Colour.Hex("#FBF1EF"), Padding = new(12, 8), SpaceBefore = 3, SpaceAfter = 3, KeepTogether = true },
                Section("Spare parts", "prices"),
                Text("Parts that wear out are in the grey cabinet. Take what you need and write it down; the prices below are what the workshop pays.", new Footnote("Without tax, as of March 2026. They change every spring, and the list by the cabinet is newer than this one.")),
                new Table(new TableColumn(Width.Auto) { NamesRows = true }, Width.Share(), new TableColumn(Width.Auto), new TableColumn(Width.Auto) { LineUpAt = '.', Style = new() { Unbroken = true } })
                {
                    Header = [new("Number", "Part", "Machine", new("Price, EUR") { Align = Align.Right })],
                    HeaderBackground = Pale,
                    HeaderStyle = new() { Bold = true, Colour = Ink },
                    TopLine = new(1, Ink),
                    BottomLine = new(1, Ink),
                    RowLine = new(0.4, Colour.Grey(205)),
                    Padding = new(5, 3.5),
                    Style = new() { Font = Liberation.Sans, Size = 9 },
                    SpaceBefore = 3,
                    Rows =
                    [
                        new("A-104", "Drive belt", "Lathe", "18.40"),
                        new("A-109", "Set of jaws for the chuck, hardened", "Lathe", "236.00"),
                        new("A-117", "Blade, 254 mm across, 80 teeth, for hardwood and plywood", "Saw", "1,064.00"),
                        new("A-118", "Blade, 254 mm across, 24 teeth, for cutting along the grain", "Saw", "87.50"),
                        new("B-020", "Goggles, one size", "", "6.90"),
                    ],
                },

                Chapter("Questions we often hear", "questions"),
                new MultiColumn(2,
                    Question("May I bring my own tools?"),
                    Text("Yes, when the person on duty has seen them. Anything with a plug gets a green sticker first, and the sticker is good for a year."),
                    Question("Who sharpens the blades?"),
                    Text("Not we. They are sent away twice a year, in April and in October. A blade that burns the wood in between goes into the red box, and a new one comes from the cabinet, as ", Number("prices"), " says."),
                    Question("May I work here alone?"),
                    Text("At the bench, yes. At the machines of ", Chapter("machines"), ", never: somebody has to be near enough to hear you call."),
                    Question("What if I break something?"),
                    Text("Switch it off, hang the red card on it and tell the person on duty. Things break. What makes us cross is a broken machine without a card."),
                    Question("Can I stay after hours?"),
                    Text("Until eight, when two of you stay. The compressor is switched off at six because of the neighbours, who were here before us."),
                    Question("Where do offcuts go?"),
                    Text("Anything longer than your forearm goes on the rack, the rest into the stove box. Boards with glue in them never go into the stove."))
                { Gap = 5, ColumnGap = 22, Line = new(0.5, Colour.Grey(200)), Style = new() { Size = 10 } },

                Chapter("Signatures", "sign") with { KeepWithNext = true },
                new Paragraph("I have read this handbook, I know where the first aid kit hangs, and I will ask before I guess.") { KeepWithNext = true },
                new Column(new Paragraph("Name ", new Leader('.')), new Paragraph("Date ", new Leader('.'), " Signature ", new Leader('.'))) { Gap = 22, SpaceBefore = 22, KeepTogether = true },
            ],
        };
    }

    /// <summary>Headings stand nearer to what follows than to what came before.</summary>
    private static Heading Chapter(string title, string id) => new(1, title) { Id = id, SpaceBefore = 18, SpaceAfter = 2 };

    private static Heading Section(string title, string id) => new(2, title) { Id = id, SpaceBefore = 7 };

    private static Paragraph Question(string text) => new(text) { Style = new() { Font = Liberation.Sans, Size = 9.5, Bold = true, Colour = Ink }, SpaceBefore = 5, KeepWithNext = true };

    private static Paragraph Text(params IReadOnlyList<Inline> content) => new(content) { Align = Align.Justify };

    private static Link Page(string id) => new("#" + id, "page\u00A0", new PageOf(id));

    private static Link Number(string id) => new("#" + id, "section\u00A0", new NumberOf(id));

    private static Link Chapter(string id) => new("#" + id, "chapter\u00A0", new NumberOf(id));
}
