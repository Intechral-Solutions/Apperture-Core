namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// A secret a step may read, such as a password. It holds no value: the step asks for it when it needs it, and Apperture then
/// checks who owns it. Writing this object to a log or a message shows nothing.
/// </summary>
public sealed class SecretInput(Func<CancellationToken, ValueTask<string>> read)
{
    private readonly Func<CancellationToken, ValueTask<string>> _read = read ?? throw new ArgumentNullException(nameof(read));

    /// <summary>The secret text. Never log it, store it or put it in a message.</summary>
    public ValueTask<string> ReadAsync(CancellationToken cancellationToken = default) => _read(cancellationToken);

    public override string ToString() => "(secret)";
}
