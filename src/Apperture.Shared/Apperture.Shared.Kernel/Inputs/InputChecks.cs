namespace Apperture.Shared.Kernel.Inputs;

/// <summary>Something wrong with one input: a value that was given, or its definition. The message can be shown as it is.</summary>
public sealed record InputProblem(string Field, string Message)
{
    /// <summary>A launch gave a value that only Apperture may set.</summary>
    public static InputProblem SetByApperture(string name) => new(name, $"'{name}' is set by Apperture and cannot be given at launch.");
}

/// <summary>What to check, which depends on where the values came from.</summary>
public sealed record InputCheckOptions
{
    private InputCheckOptions()
    {
    }

    /// <summary>A person or an API caller starts a run. Everything is checked.</summary>
    public static InputCheckOptions Launch { get; } = new() { RefuseUnknown = true, RefusePlatformSupplied = true, RequireValues = true, ApplyLimits = true };

    /// <summary>Apperture starts a run with values it worked out itself, such as the retry of one item.</summary>
    public static InputCheckOptions PlatformStart { get; } = Launch with { RefusePlatformSupplied = false };

    /// <summary>An earlier run is repeated with its saved values. A name that is no longer an input is left out.</summary>
    public static InputCheckOptions Retry { get; } = PlatformStart with { RefuseUnknown = false };

    /// <summary>
    /// A run that was already accepted is about to start. Only the types are read: a limit that changed since does not fail a
    /// request that was valid when it was made.
    /// </summary>
    public static InputCheckOptions AcceptedRun { get; } = Retry with { RequireValues = false, ApplyLimits = false };

    public bool RefuseUnknown { get; init; }

    public bool RefusePlatformSupplied { get; init; }

    public bool RequireValues { get; init; }

    public bool ApplyLimits { get; init; }
}

/// <summary>The outcome of a check: typed values with defaults filled in, and every problem found.</summary>
public sealed record InputCheckResult(IReadOnlyDictionary<string, object?> Values, IReadOnlyList<InputProblem> Problems)
{
    public bool IsValid => Problems.Count == 0;

    /// <summary>Where each value came from: one of <see cref="InputSources"/> for every name in <see cref="Values"/> that is known.</summary>
    public IReadOnlyDictionary<string, string> Sources { get; init; } = new Dictionary<string, string>();

    /// <summary>Every problem in one line of text.</summary>
    public string Message => string.Join(" ", Problems.Select(p => p.Message));
}

/// <summary>An input specification is faulty, so nothing can be asked or checked with it.</summary>
public sealed class InputSpecificationException : InvalidOperationException
{
    public InputSpecificationException(string message, IReadOnlyList<InputProblem> problems)
        : base(message) => Problems = problems;

    public IReadOnlyList<InputProblem> Problems { get; }
}

/// <summary>Saved values cannot be read as the inputs that the running code declares. The message names every field.</summary>
public sealed class InputReadException : InvalidOperationException
{
    /// <summary>The failure code in the optional run-failed platform event. The run record holds the message, not this code.</summary>
    public const string FailureCode = "inputs_unreadable";

    public InputReadException(IReadOnlyList<InputProblem> problems)
        : base("The run's inputs could not be read. " + string.Join(" ", problems.Select(p => p.Message))) => Problems = problems;

    public IReadOnlyList<InputProblem> Problems { get; }
}
