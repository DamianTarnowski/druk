# Druk.Charts

Charts for documents made with [Druk](https://www.nuget.org/packages/Druk). They are shapes and not pictures, so they stay sharp at every size, their words can be
found and copied, and a chart takes a few kilobytes.

```csharp
using Druk;
using Druk.Charts;

new Chart(["Jan", "Feb", "Mar", "Apr"], new Bars("Sales", [310, 298, 342, 356]) { Highlight = 3 }, new Trend("Plan", [300, 310, 320, 330]) { Dashed = true })
{
    Height = 140,
    Limits = [new("Capacity", 400)],
    Axis = new() { Format = tonnes => $"{tonnes} t" },
}
```

| | |
|---|---|
| `Chart` with `Bars` | One kind of bars, several side by side or `Stacked`, standing or `Sideways`, below zero too, one of them highlighted |
| `Chart` with `Trend` | Lines, filled or dashed, with gaps where a number is not known; also over bars |
| `Shares` | A ring with the amounts and percentages of its parts. The percentages always make 100 |
| `Sparkline` | A small line for a cell of a table |

- The axis ends on round numbers. Bars start at zero, always.
- Lines are named beside their ends, and the names move apart when they would touch. The value that matters is written on the chart; `Labels.All` writes every one.
- What cannot be read is refused with a reason that says what would help: names that do not fit, more series than colours.
- The colours were chosen so that neighbours differ for people who do not tell red from green.
- In a tagged file a chart says all of its numbers to those who cannot see it.
- A chart is an ordinary block: it stands in columns and tables, keeps its distance and has an `Id`. Your own kinds can be made the same way, from `Canvas` in Druk.
