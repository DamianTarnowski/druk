namespace Druk;

/// <summary>One way in which the letters of a variable font can change.</summary>
/// <param name="Tag">Its four letters, such as <c>wght</c> for the weight, <c>wdth</c> for the width and <c>slnt</c> for the slant.</param>
/// <param name="Name">What the font calls it.</param>
/// <param name="Least">The least value.</param>
/// <param name="Usual">The value at which the font was drawn, which counts when nothing else is asked for.</param>
/// <param name="Most">The greatest value.</param>
public sealed record FontAxis(string Tag, string Name, double Least, double Usual, double Most);
