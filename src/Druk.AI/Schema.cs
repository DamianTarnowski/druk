namespace Druk.AI;

/// <summary>What a model is told about the answer it has to give.</summary>
internal static class Schema
{
    /// <summary>
    /// Written for the strict modes of all large providers at once, so with the least that any of them takes: every property is required and nothing else may be there, the
    /// kind of a block is an enum of one word, nothing refers to anything, there are no limits of numbers or lengths and no property may be null, which some count as a union. What
    /// does not apply is empty instead. The reader checks everything the schema cannot say.
    /// </summary>
    public const string Text = Head + Blocks + Tail;

    /// <summary>A schema with clauses, which only contracts and the like need. For everything else they would be one more way to go wrong.</summary>
    public static string With(string schema, ClauseLook clauses, FontFamily font)
    {
        var (far, near) = AnswerReader.Example(clauses, font);
        var marks = clauses.Levels.Select((_, level) => string.Join(' ', Enumerable.Range(1, 3).Select(clauses.Marker(level + 1, 1)))).ToArray();
        var called = (near == far ? $"such as {far}" : $"such as {far}, or {near} in the same section").Replace('\u00A0', ' ');
        // "§ 3 ust. 2" says what it is, and "3(b)" does not.
        var word = far.Length > 0 && (char.IsAsciiDigit(far[0]) || far[0] == '(') ? "Write only the word for it before, as in clause [[id]], and no number yourself: it changes" : "Write no such words and numbers yourself: they change";
        const string Heading = """
                "type": { "type": "string", "enum": ["heading"] },
                "level": { "type": "integer", "description": "1 for a chapter, 2 for a section in it, 3 for a part of a section." },
                "text": { "type": "string" }
              },
              "required": ["type", "level", "text"],
              "additionalProperties": false
            },
        """;
        var other = """
                "type": { "type": "string", "enum": ["heading"] },
                "id": { "type": "string", "description": "A short name, such as payment, by which texts refer to this section as [[payment]]. No two headings or clauses have the same. Empty when no text refers to it." },
                "level": { "type": "integer", "description": "1 for a section, 2 for a part of one. The program numbers those of level 1 as {{SECTIONS}}: do not write the number." },
                "unnumbered": { "type": "boolean", "description": "true for a heading of level 1 that is no section and gets no number, such as that of an annex. Texts say its name in words and not as [[id]]. Otherwise false." },
                "text": { "type": "string" }
              },
              "required": ["type", "id", "level", "unnumbered", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "The provisions of a contract, of terms or of a statute, each a clause with a number. The program counts them: {{LEVELS}}. It goes on counting after a table or another block, and begins anew under the next heading of level 1.",
              "properties": {
                "type": { "type": "string", "enum": ["clauses"] },
                "items": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "id": { "type": "string", "description": "A short name, such as late_payment, by which texts refer to this clause as [[late_payment]]. No two headings or clauses have the same. Empty when no text refers to it." },
                      "level": { "type": "integer", "description": "1 for a clause, 2 for a point under the last clause of level 1, and so on, down to {{DEEPEST}}. The first one of a block has the level 1." },
                      "text": { "type": "string", "description": "Without its number." }
                    },
                    "required": ["id", "level", "text"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "items"],
              "additionalProperties": false
            },
        """.Replace("{{SECTIONS}}", Quoted(string.Join(", ", Enumerable.Range(1, 3).Select(clauses.Number))), StringComparison.Ordinal)
            .Replace("{{LEVELS}}", Quoted(string.Join(", under these ", marks)), StringComparison.Ordinal)
            .Replace("{{DEEPEST}}", $"{clauses.Levels.Count}", StringComparison.Ordinal);
        const string Notes = "and [^id] where a note or a source belongs.";
        var where = $"[^id] where a note or a source belongs, and [[id]] where the text speaks of a clause or a section with this id. The program prints there what it is called, {Quoted(called)}. {word} when a clause is added.";
        schema = Put(schema, Heading, other);
        return schema.Contains(Notes, StringComparison.Ordinal) ? Put(schema, Notes, where) : Put(schema, Changes, Changes + $" A text may hold {where}");

        static string Quoted(string text) => System.Text.Json.JsonEncodedText.Encode(text, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

        static string Put(string schema, string old, string other)
        {
            // The two stand at different depths in the two schemas.
            old = old.ReplaceLineEndings("\n");
            var at = schema.ReplaceLineEndings("\n").IndexOf(old, StringComparison.Ordinal);
            return at < 0 ? throw new InvalidOperationException("The schema has changed.") : schema.ReplaceLineEndings("\n").Remove(at, old.Length).Insert(at, other.ReplaceLineEndings("\n"));
        }
    }

    private const string Changes = "Whatever you do not name stays as it is, letter by letter.";

    private const string Head = """
        {
          "type": "object",
          "description": "A business document that is printed as PDF. A program does the layout: fonts, colours, page numbers, totals and the form of numbers and dates. You give the contents. Fields called text, and cells of columns of the type text, may hold this Markdown and no other: **bold**, *italic*, `code`, links as [words](https://example.com), and [^id] where a note or a source belongs. No HTML, no headings, lists, tables, pictures or lines of code inside a text: there are blocks for them. Where something has to stand that you were not told, such as a name, a date or an amount, write what is missing in double braces, for example {{date of signing}}: it is marked and filled in later. Never invent it. Write everything in the language of the document. A field that does not apply is an empty string or an empty list.",
          "properties": {
            "title": { "type": "string", "description": "The title, printed large on top of the first page. Do not repeat it as a heading. Plain text." },
            "subtitle": { "type": "string", "description": "A line under the title, or empty. Plain text." },
            "language": { "type": "string", "description": "The language of the document as a BCP 47 tag, such as en-GB or pl. Numbers and dates are printed the way that is usual in it." },
            "author": { "type": "string", "description": "The person or company the document comes from. Empty unless you were told." },
            "date": { "type": "string", "description": "The date of the document as YYYY-MM-DD, if the task says it. Otherwise an empty string: never guess it." },
            "blocks": {
              "type": "array",
              "description": "What the document says, from the top.",
              "items": 
        """;

    /// <summary>One block of any kind.</summary>
    private const string Blocks = """
        {
          "anyOf": [
            {
              "type": "object",
              "description": "A heading over the blocks that follow it.",
              "properties": {
                "type": { "type": "string", "enum": ["heading"] },
                "level": { "type": "integer", "description": "1 for a chapter, 2 for a section in it, 3 for a part of a section." },
                "text": { "type": "string" }
              },
              "required": ["type", "level", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "One paragraph of text.",
              "properties": {
                "type": { "type": "string", "enum": ["paragraph"] },
                "text": { "type": "string" }
              },
              "required": ["type", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "A list of points.",
              "properties": {
                "type": { "type": "string", "enum": ["list"] },
                "style": { "type": "string", "enum": ["bullets", "numbers", "letters"], "description": "What stands before the points: dots, 1. 2. 3. or a) b) c). The program writes it, so do not put it in the text." },
                "items": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "text": { "type": "string" },
                      "level": { "type": "integer", "description": "1 for a point of the list, 2 for a point under the last one of level 1, 3 for one under that." }
                    },
                    "required": ["text", "level"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "style", "items"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "A table. Rows with a sum are added by the program: never write one yourself, but set sum and total_label.",
              "properties": {
                "type": { "type": "string", "enum": ["table"] },
                "title": { "type": "string", "description": "What the table shows, printed above it, or empty." },
                "columns": {
                  "type": "array",
                  "description": "At least one. More than eight seldom fit on a page.",
                  "items": {
                    "type": "object",
                    "properties": {
                      "header": { "type": "string", "description": "The name of the column, without the unit." },
                      "type": { "type": "string", "enum": ["text", "number", "amount", "date"], "description": "number: a count or a measure. amount: money, printed with at least two decimal places. date: a day." },
                      "unit": { "type": "string", "description": "For number and amount: the currency or the unit of all cells, such as EUR, kg or %. Otherwise empty." },
                      "align": { "type": "string", "enum": ["auto", "left", "center", "right"], "description": "auto is right for numbers and left for the rest." },
                      "sum": { "type": "boolean", "description": "Whether the program adds up the numbers of this column below the table." }
                    },
                    "required": ["header", "type", "unit", "align", "sum"],
                    "additionalProperties": false
                  }
                },
                "rows": {
                  "type": "array",
                  "description": "The rows, each with one cell for every column, in the same order. Cells are strings: text as it is, a number or an amount with digits and a decimal point only, such as 1234.50 or -3, a date as YYYY-MM-DD, or {{what is missing}} in any of them. An empty string is an empty cell.",
                  "items": { "type": "array", "items": { "type": "string" } }
                },
                "total_label": { "type": "string", "description": "What stands before the sums, such as Total. Empty when no column has a sum." }
              },
              "required": ["type", "title", "columns", "rows", "total_label"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "Short facts, each a name with its value, such as Customer: Example Ltd or Valid until: 31 May. For what is not a table.",
              "properties": {
                "type": { "type": "string", "enum": ["facts"] },
                "items": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string", "description": "Without a colon at the end." },
                      "text": { "type": "string", "description": "The value." }
                    },
                    "required": ["name", "text"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "items"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "A frame with something the reader must not miss. Use few of them.",
              "properties": {
                "type": { "type": "string", "enum": ["callout"] },
                "tone": { "type": "string", "enum": ["note", "success", "warning", "critical"] },
                "title": { "type": "string", "description": "A few words, or empty." },
                "text": { "type": "string" }
              },
              "required": ["type", "tone", "title", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "The words of somebody else, exactly as they were said or written.",
              "properties": {
                "type": { "type": "string", "enum": ["quote"] },
                "text": { "type": "string", "description": "Without quotation marks around it." },
                "by": { "type": "string", "description": "Who said it, or empty." }
              },
              "required": ["type", "text", "by"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "Lines of a program, of a file or of a terminal, printed letter by letter with their indentation.",
              "properties": {
                "type": { "type": "string", "enum": ["code"] },
                "text": { "type": "string", "description": "The code itself, without ``` around it. Nothing in it is Markdown. Lines of more than 80 letters are broken." }
              },
              "required": ["type", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "A chart of numbers that you know. Never invent them.",
              "properties": {
                "type": { "type": "string", "enum": ["chart"] },
                "kind": { "type": "string", "enum": ["bars", "stacked_bars", "horizontal_bars", "line", "area", "shares"], "description": "bars compare, horizontal_bars are for long names, line and area show change over time, shares are the parts of a whole and take one series without numbers below zero." },
                "title": { "type": "string", "description": "What the chart shows, printed above it, or empty." },
                "description": { "type": "string", "description": "What can be seen in the chart, in one sentence, for people who cannot see it." },
                "unit": { "type": "string", "description": "The unit of all numbers, such as EUR, t or %, or empty." },
                "names": { "type": "array", "description": "What the numbers belong to: months, places, products. Short, and without the values: the program prints them itself.", "items": { "type": "string" } },
                "series": {
                  "type": "array",
                  "description": "At most eight.",
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string", "description": "What the numbers are. A chart with one series shows it only when it has no title." },
                      "values": { "type": "array", "description": "One number for every entry of names, in the same order. null for one that is not known.", "items": { "type": ["number", "null"] } }
                    },
                    "required": ["name", "values"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "kind", "title", "description", "unit", "names", "series"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "A QR code. Only for an address or a text that you were given.",
              "properties": {
                "type": { "type": "string", "enum": ["qr"] },
                "content": { "type": "string", "description": "What a phone reads, such as https://example.com." },
                "text": { "type": "string", "description": "What the code is for, printed beside it." }
              },
              "required": ["type", "content", "text"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "Lines on which people sign.",
              "properties": {
                "type": { "type": "string", "enum": ["signatures"] },
                "people": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string", "description": "The name printed under the line that Druk draws, or empty. No underscores." },
                      "role": { "type": "string", "description": "Such as For the supplier, or empty." }
                    },
                    "required": ["name", "role"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "people"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "What follows begins on a new page. Only before something that must begin on a page of its own, such as an annex. You do not see how long the text is, and the program divides it into pages by itself, so do not use this to reach a number of pages.",
              "properties": { "type": { "type": "string", "enum": ["page_break"] } },
              "required": ["type"],
              "additionalProperties": false
            },
            {
              "type": "object",
              "description": "The list of sources, mostly at the end. The program numbers them, and [^id] in a text becomes a link to the source with that id. Only sources that you were given or have opened.",
              "properties": {
                "type": { "type": "string", "enum": ["sources"] },
                "title": { "type": "string", "description": "The heading over the list, such as Sources, or empty." },
                "items": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "id": { "type": "string", "description": "A short name, such as s1. No two sources or notes have the same." },
                      "title": { "type": "string" },
                      "url": { "type": "string", "description": "An address with http or https, or empty." },
                      "details": { "type": "string", "description": "Author, publisher, page or date, or empty." }
                    },
                    "required": ["id", "title", "url", "details"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["type", "title", "items"],
              "additionalProperties": false
            }
          ]
        }
        """;

    private const string Tail = """
        
            },
            "notes": {
              "type": "array",
              "description": "Notes at the foot of the page on which [^id] stands in a text. Every one of them has to be referred to. What stands in a block of the type sources does not belong here as well. Empty when there are none.",
              "items": {
                "type": "object",
                "properties": {
                  "id": { "type": "string", "description": "A short name, such as n1." },
                  "text": { "type": "string" }
                },
                "required": ["id", "text"],
                "additionalProperties": false
              }
            }
          },
          "required": ["title", "subtitle", "language", "author", "date", "blocks", "notes"],
          "additionalProperties": false
        }
        """;

    /// <summary>The same for changes to a document that is there already.</summary>
    /// <summary>The schema of changes to a Word file, by the same rules.</summary>
    public const string Word = """
        {
          "type": "object",
          "description": "Changes to a Word file. You were given its text with a number before every paragraph. All numbers here mean those, whatever else changes. People see every change in Word and accept or refuse it.",
          "properties": {
            "edits": {
              "type": "array",
              "description": "The changes and comments. Empty when there is nothing to change or to say.",
              "items": {
                "anyOf": [
                  {
                    "type": "object",
                    "description": "Puts some words of a paragraph into other ones. The best choice whenever a sentence, a name, a date or a number changes.",
                    "properties": {
                      "type": { "type": "string", "enum": ["words"] },
                      "paragraph": { "type": "integer", "description": "The number of the paragraph." },
                      "old": { "type": "string", "description": "The words as they stand there, letter by letter, and so many of them that they stand in the paragraph only once." },
                      "new": { "type": "string", "description": "What comes in their place. Empty to take them out." },
                      "comment": { "type": "string", "description": "A comment next to the change for those who read it, such as why it is needed. Empty for none." }
                    },
                    "required": ["type", "paragraph", "old", "new", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Gives a paragraph a new text. Only the words that differ are shown as changed. Also for writing into an empty cell of a table.",
                    "properties": {
                      "type": { "type": "string", "enum": ["text"] },
                      "paragraph": { "type": "integer" },
                      "text": { "type": "string", "description": "The whole text, without the number that Word writes before it." },
                      "comment": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "text", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Takes a whole paragraph out.",
                    "properties": {
                      "type": { "type": "string", "enum": ["delete"] },
                      "paragraph": { "type": "integer" },
                      "comment": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Puts one new paragraph in. For several, give several of these with the same number: they stand in the order of this list.",
                    "properties": {
                      "type": { "type": "string", "enum": ["insert"] },
                      "paragraph": { "type": "integer", "description": "The number of the paragraph it stands next to." },
                      "place": { "type": "string", "enum": ["after", "before"] },
                      "like": { "type": "integer", "description": "The number of a paragraph that looks and is numbered as the new one shall be, for example another clause of the same level. 0 for the one it stands next to." },
                      "restart": { "type": "boolean", "description": "true when the new paragraph begins a list of its own that counts from the start, such as the first point of a new section. The new ones behind it with the same like go on with it. Otherwise false, and it goes on with the list of the paragraph it is like." },
                      "text": { "type": "string", "description": "Only the text, without the number that Word writes before it and without any marks for headings." },
                      "comment": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "place", "like", "restart", "text", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Puts one new row into a table.",
                    "properties": {
                      "type": { "type": "string", "enum": ["insert_row"] },
                      "paragraph": { "type": "integer", "description": "The number of any paragraph in the row that it stands next to." },
                      "place": { "type": "string", "enum": ["below", "above"] },
                      "cells": { "type": "array", "description": "The text of every cell, from the first to the last. As many as that row has.", "items": { "type": "string" } },
                      "comment": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "place", "cells", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Takes a whole row out of a table. Amounts that were added up from its rows do not change by themselves.",
                    "properties": {
                      "type": { "type": "string", "enum": ["delete_row"] },
                      "paragraph": { "type": "integer", "description": "The number of any paragraph in the row." },
                      "comment": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "comment"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Only a comment, and nothing changes: a question, a risk, an answer to somebody's comment.",
                    "properties": {
                      "type": { "type": "string", "enum": ["comment"] },
                      "paragraph": { "type": "integer" },
                      "quote": { "type": "string", "description": "The words it is about, letter by letter. Empty for the whole paragraph." },
                      "text": { "type": "string" }
                    },
                    "required": ["type", "paragraph", "quote", "text"],
                    "additionalProperties": false
                  }
                ]
              }
            }
          },
          "required": ["edits"],
          "additionalProperties": false
        }
        """;

    public const string Edits = """
        {
          "type": "object",
          "description": "Changes to a business document. You were given it as JSON in which every block has its number, block, and every row of a table its number, row. All numbers here mean that document, as it was before any of the changes. Change only what you were asked to change, with the smallest edit that does it. Whatever you do not name stays as it is, letter by letter.",
          "properties": {
            "edits": {
              "type": "array",
              "description": "The changes. Empty when nothing has to be changed.",
              "items": {
                "anyOf": [
                  {
                    "type": "object",
                    "description": "Puts some words of a block into other ones. The best choice whenever a sentence, a name, a date or a number changes.",
                    "properties": {
                      "type": { "type": "string", "enum": ["words"] },
                      "block": { "type": "integer", "description": "The number of the block." },
                      "old": { "type": "string", "description": "Words as they stand in one text or cell of the block now, copied exactly, with their Markdown. They have to occur in the block only once, so take as many as it needs." },
                      "new": { "type": "string", "description": "What stands there instead. Empty to take them out." }
                    },
                    "required": ["type", "block", "old", "new"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Puts rows into a table, takes some out or replaces them.",
                    "properties": {
                      "type": { "type": "string", "enum": ["rows"] },
                      "block": { "type": "integer", "description": "The number of the block with the table." },
                      "first": { "type": "integer", "description": "The number of the first row that is taken out, or of the row before which the new ones come. One more than the last number to put them at the end." },
                      "remove": { "type": "integer", "description": "How many rows are taken out from there. 0 to take out none." },
                      "rows": { "type": "array", "description": "The rows that come there, each with one cell for every column. Empty to put in none.", "items": { "type": "array", "items": { "type": "string" } } }
                    },
                    "required": ["type", "block", "first", "remove", "rows"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Puts blocks into the document, takes some out or replaces them.",
                    "properties": {
                      "type": { "type": "string", "enum": ["blocks"] },
                      "first": { "type": "integer", "description": "The number of the first block that is taken out, or of the block before which the new ones come. One more than the last number to put them at the end." },
                      "remove": { "type": "integer", "description": "How many blocks are taken out from there. 0 to take out none." },
                      "blocks": {
                        "type": "array",
                        "description": "The blocks that come there, without numbers. Empty to put in none.",
                        "items":
        """ + "\n" + Blocks + "\n" + """
                      }
                    },
                    "required": ["type", "first", "remove", "blocks"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Gives another value to one of the fields that stand before the blocks.",
                    "properties": {
                      "type": { "type": "string", "enum": ["field"] },
                      "name": { "type": "string", "enum": ["title", "subtitle", "language", "author", "date"] },
                      "value": { "type": "string" }
                    },
                    "required": ["type", "name", "value"],
                    "additionalProperties": false
                  },
                  {
                    "type": "object",
                    "description": "Adds a note at the foot of the page, to which a text refers as [^id], or gives one with this id another text. A note that no text refers to any more goes by itself.",
                    "properties": {
                      "type": { "type": "string", "enum": ["note"] },
                      "id": { "type": "string" },
                      "text": { "type": "string" }
                    },
                    "required": ["type", "id", "text"],
                    "additionalProperties": false
                  }
                ]
              }
            }
          },
          "required": ["edits"],
          "additionalProperties": false
        }
        """;
}
