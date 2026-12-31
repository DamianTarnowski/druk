using Druk.Fonts;

namespace Druk.Samples;

/// <summary>What a language model might answer to the schema of Druk.AI, and the documents it becomes. Everything in it is made up.</summary>
public static class Answers
{
    /// <summary>A report with sources, a table with sums and a chart.</summary>
    public const string Report = """
        {
          "title": "Deliveries in the third quarter",
          "subtitle": "What slowed them down, and what to change before winter",
          "language": "en-GB",
          "author": "Signpost Ltd, Operations",
          "date": "2026-10-05",
          "blocks": [
            { "type": "paragraph", "text": "We delivered **1,284 orders** between July and September, 9% more than in the quarter before. The share that arrived on the promised day fell from 96% to 91%, below the 94% we agree on with customers.[^sla] Almost all of the difference comes from one depot." },
            { "type": "callout", "tone": "warning", "title": "To be decided this month", "text": "Whether *Millbrook* gets a second evening shift from November. Without one we expect to miss the target again in December." },
            { "type": "heading", "level": 1, "text": "Where the time went" },
            { "type": "chart", "kind": "bars", "title": "Orders delivered late", "description": "Late orders rose from 21 in July to 58 in September.", "unit": "", "names": ["July", "August", "September"], "series": [{ "name": "Late orders", "values": [21, 34, 58] }] },
            { "type": "paragraph", "text": "The road works on the A19 began on 24 August and added about 40 minutes to every trip from Millbrook.[^road] Trucks came back too late for the evening load, so orders waited for the next day." },
            { "type": "table", "title": "Depots compared", "columns": [
                { "header": "Depot", "type": "text", "unit": "", "align": "auto", "sum": false },
                { "header": "Orders", "type": "number", "unit": "", "align": "auto", "sum": true },
                { "header": "On time", "type": "number", "unit": "%", "align": "auto", "sum": false },
                { "header": "Cost of delays", "type": "amount", "unit": "GBP", "align": "auto", "sum": true },
                { "header": "Last inspected", "type": "date", "unit": "", "align": "auto", "sum": false } ],
              "rows": [["Millbrook", "512", "83.5", "4180", "2026-09-14"], ["Harrow Lane", "431", "95.1", "655.50", "2026-08-02"], ["Northgate", "341", "97.4", "120", "2026-07-21"]], "total_label": "Total" },
            { "type": "heading", "level": 1, "text": "What we suggest" },
            { "type": "list", "style": "numbers", "items": [
                { "text": "Load the evening trucks in Millbrook in two waves, at 17:00 and 20:00.", "level": 1 },
                { "text": "This needs two more people for four evenings a week.", "level": 2 },
                { "text": "It can start within ten days.", "level": 2 },
                { "text": "Send orders for the north-east from Northgate until the road is open again.", "level": 1 },
                { "text": "Tell customers the evening before when a delivery will be late.", "level": 1 } ] },
            { "type": "quote", "text": "I do not mind a day more. I mind finding out at five in the afternoon.", "by": "A customer in the September survey[^survey]" },
            { "type": "sources", "title": "Sources", "items": [
                { "id": "road", "title": "A19 works: closures and diversions", "url": "https://example.com/roads/a19", "details": "Regional roads office, August 2026" },
                { "id": "survey", "title": "Customer survey, September 2026", "url": "", "details": "212 answers" } ] }
          ],
          "notes": [{ "id": "sla", "text": "Section 4 of the general terms. A day is late when the goods arrive after 18:00." }]
        }
        """;

    /// <summary>An offer in Polish with a table of prices and places to sign.</summary>
    public const string Offer = """
        {
          "title": "Oferta nr 2026/147",
          "subtitle": "Wymiana oznakowania na terenie gminy Górne Źródła",
          "language": "pl",
          "author": "Drogowskaz sp. z o.o.",
          "date": "2026-12-31",
          "blocks": [
            { "type": "facts", "items": [
                { "name": "Zamawiający", "text": "Gmina Górne Źródła, ul. Kościelna 1" }, { "name": "Oferta ważna do", "text": "31 stycznia 2027 r." },
                { "name": "Termin wykonania", "text": "6 tygodni od podpisania umowy" }, { "name": "Kontakt", "text": "[biuro@example.com](mailto:biuro@example.com)" } ] },
            { "type": "paragraph", "text": "Dziękujemy za zapytanie. Proponujemy wymianę **47 znaków** razem z konstrukcjami wsporczymi. Cena obejmuje demontaż, wywóz starych znaków i montaż nowych, bez kosztów zajęcia pasa drogowego.[^pas]" },
            { "type": "table", "title": "", "columns": [
                { "header": "Pozycja", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Ilość", "type": "number", "unit": "szt.", "align": "auto", "sum": false },
                { "header": "Cena netto", "type": "amount", "unit": "zł", "align": "auto", "sum": false }, { "header": "Wartość netto", "type": "amount", "unit": "zł", "align": "auto", "sum": true } ],
              "rows": [["Znak ostrzegawczy A-7, folia II generacji", "22", "187.34", "4121.48"], ["Znak zakazu B-20, folia II generacji", "25", "214.00", "5350.00"], ["Konstrukcja wsporcza ocynkowana, 3,5 m", "47", "162.50", "7637.50"], ["Demontaż i wywóz", "1", "3900", "3900"]],
              "total_label": "Razem netto" },
            { "type": "callout", "tone": "note", "title": "Rabat przy szybkiej decyzji", "text": "Przy zamówieniu do 15 stycznia udzielamy 4% rabatu na konstrukcje wsporcze." },
            { "type": "heading", "level": 1, "text": "Warunki" },
            { "type": "list", "style": "bullets", "items": [ { "text": "Płatność w ciągu 30 dni od odbioru robót.", "level": 1 }, { "text": "Gwarancja na znaki: 84 miesiące, na montaż: 36 miesięcy.", "level": 1 }, { "text": "Odbiór częściowy jest możliwy po wymianie co najmniej 20 znaków.", "level": 1 } ] },
            { "type": "qr", "content": "https://example.com/oferty/2026-147", "text": "Szczegóły i zdjęcia proponowanych znaków są na stronie oferty." },
            { "type": "signatures", "people": [ { "name": "Anna Wzorcowa", "role": "Za wykonawcę" }, { "name": "", "role": "Za zamawiającego" } ] }
          ],
          "notes": [{ "id": "pas", "text": "Opłatę za zajęcie pasa drogowego ustala zarządca drogi. Wniosek składamy w imieniu gminy." }]
        }
        """;

    /// <summary>The minutes of a meeting.</summary>
    public const string Note = """
        {
          "title": "Notatka ze spotkania",
          "subtitle": "",
          "language": "pl",
          "author": "",
          "date": "2026-12-14",
          "blocks": [
            { "type": "facts", "items": [ { "name": "Obecni", "text": "Anna Wzorcowa, Piotr Przykładowy, Ewa Zmyślona" }, { "name": "Temat", "text": "Nowy magazyn w Dolnej" } ] },
            { "type": "heading", "level": 1, "text": "Ustalenia" },
            { "type": "list", "style": "bullets", "items": [
                { "text": "Hala ma być gotowa **do końca marca**; opóźnienie dachu nadrabiamy na instalacjach.", "level": 1 },
                { "text": "Regały zamawiamy u dotychczasowego dostawcy, bo inni nie zdążą.", "level": 1 },
                { "text": "Zgłoszenie do nadzoru budowlanego składa Piotr.", "level": 1 } ] },
            { "type": "heading", "level": 1, "text": "Kto i co" },
            { "type": "table", "title": "", "columns": [ { "header": "Zadanie", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Kto", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Do kiedy", "type": "date", "unit": "", "align": "auto", "sum": false } ],
              "rows": [["Potwierdzić termin dostawy regałów", "Ewa", "2026-12-18"], ["Zgłoszenie do nadzoru", "Piotr", "2027-01-08"], ["Plan przeprowadzki, pierwsza wersja", "Anna", "2027-01-15"]], "total_label": "" },
            { "type": "paragraph", "text": "Następne spotkanie: 11 stycznia, godz. 10:00." }
          ],
          "notes": []
        }
        """;

    /// <summary>A technical note: a comparison in words, code, shares in percent and a form to fill in.</summary>
    public const string Comparison = """
        {
          "title": "Telling the browser that something has changed", "subtitle": "Two ways for the order screen", "language": "en-GB", "author": "", "date": "",
          "blocks": [
            { "type": "paragraph", "text": "The order screen has to show new orders within a few seconds. Both ways below do that. They differ in what they cost and in what can go wrong.\n[^p] [^c]" },
            { "type": "table", "title": "The two ways compared",
              "columns": [
                { "header": "Consideration", "type": "text", "unit": "", "align": "auto", "sum": false },
                { "header": "HTTP polling", "type": "text", "unit": "", "align": "auto", "sum": false },
                { "header": "WebSockets", "type": "text", "unit": "", "align": "auto", "sum": false }
              ],
              "rows": [
                ["Latency", "Half of the interval on average, and never less than one request.", "Milliseconds, because the server speaks as soon as something has happened."],
                ["Server load", "Every client asks again and again, also when nothing is new.", "One open connection for each client, which takes memory but hardly any work while nothing is sent."],
                ["Proxies", "Works everywhere.", "Some old ones close the connection, so the client has to open it again and ask what it missed."],
                ["Code", "A timer and one request.", "Connecting, signs of life, connecting again, and the order of messages."]
              ],
              "total_label": "" },
            { "type": "paragraph", "text": "Polling is enough to begin with:" },
            { "type": "code", "text": "async Task Follow(CancellationToken ct)\n{\n    var seen = 0L;\n    while (!ct.IsCancellationRequested)\n    {\n        foreach (var order in await orders.After(seen, ct))\n        {\n            Show(order);\n            seen = order.Number;\n        }\n        await Task.Delay(TimeSpan.FromSeconds(5), ct);\n    }\n}" },
            { "type": "chart", "kind": "shares", "title": "Requests that brought nothing new, by hour", "description": "Most requests without news come at night.", "unit": "%", "names": ["Night", "Morning", "Afternoon", "Evening"], "series": [{ "name": "Share", "values": [51.4, 9.3, 16.4, 22.9] }] },
            { "type": "heading", "level": 1, "text": "To be filled in before we decide" },
            { "type": "table", "title": "",
              "columns": [{ "header": "What we need to know", "type": "text", "unit": "", "align": "auto", "sum": false }, { "header": "Answer", "type": "text", "unit": "", "align": "right", "sum": false }],
              "rows": [["Screens open at the same time", ""], ["Longest delay that nobody minds", ""], ["Proxies between us and the shops", ""]], "total_label": "" }
          ],
          "notes": [{ "id": "p", "text": "Polling: the browser asks every few seconds." }, { "id": "c", "text": "The connection stays open all the time." }]
        }
        """;

    /// <summary>The document that an answer becomes when nothing but the typeface is chosen.</summary>
    public static Document Make(string answer) => DocumentJson.Read(answer, new() { Font = Liberation.Sans, Code = new() { Font = Liberation.Mono } }) switch
    {
        DocumentJsonResult.Done done => done.Document,
        DocumentJsonResult.Rejected rejected => throw new InvalidDataException(rejected.Message),
        _ => throw new InvalidOperationException(),
    };
}
