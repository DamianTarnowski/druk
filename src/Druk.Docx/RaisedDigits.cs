using System.Buffers;

namespace Druk.Docx;

/// <summary>Digits above and below the line. In a Word file they are ordinary ones with a look, so article 417¹ reads 4171 there.</summary>
internal static class RaisedDigits
{
    private const string Above = "⁰¹²³⁴⁵⁶⁷⁸⁹", Below = "₀₁₂₃₄₅₆₇₈₉";

    /// <summary>All signs that stand above or below the line as such.</summary>
    public static readonly SearchValues<char> All = SearchValues.Create(Above + Below + "⁻₋");

    /// <summary>A digit as it is written above or below the line.</summary>
    public static char Lifted(char digit, bool isRaised) => (isRaised ? Above : Below)[digit - '0'];
}
