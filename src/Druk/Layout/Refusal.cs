namespace Druk.Layout;

/// <summary>The document cannot be printed. Caught in <see cref="Press"/>, never seen outside the library.</summary>
internal sealed class RefusedException(DocumentRejection reason, string message) : Exception(message)
{
    public DocumentRejection Reason => reason;

    /// <summary>Where in the document, written as a program would.</summary>
    public string? Where { get; private set; }

    /// <summary>What else was found wrong.</summary>
    public IReadOnlyList<RefusedException> Others { get; set; } = [];

    /// <summary>Says where the mistake is, unless that is known already. For <c>catch ... when</c>: the answer is always no, so nothing is caught on the way up.</summary>
    public bool In(string place)
    {
        Where ??= place.Length == 0 ? null : place;
        return false;
    }

    /// <summary>A length that has to be a real number within what a PDF page can be.</summary>
    public static double Check(double value, string what, double least = 0, double most = 14_400) =>
        value >= least && value <= most ? value : throw new RefusedException(DocumentRejection.WrongNumber, FormattableString.Invariant($"{what} is {value}; it has to be from {least} to {most}."));
}

/// <summary>The way from the document to the block that is being laid out, step by step, for saying where a mistake is.</summary>
internal sealed class Way
{
    private readonly List<(string Name, int Index)> _steps = [];

    public int Length => _steps.Count;

    /// <summary>Goes into a list, or with an index of less than 0 into a single thing.</summary>
    public void Enter(string name, int index = -1) => _steps.Add((name, index));

    /// <summary>Goes back to where the way was this long.</summary>
    public void Back(int length) => _steps.RemoveRange(length, _steps.Count - length);

    /// <summary>The way as a program would write it: <c>Body[4].Rows[17].Cells[3]</c>.</summary>
    public override string ToString() => string.Join('.', _steps.Select(step => step.Index < 0 ? step.Name : FormattableString.Invariant($"{step.Name}[{step.Index}]")));
}
