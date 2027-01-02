using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Ui.Forms;

/// <summary>What would be used for an input when nobody enters anything.</summary>
/// <param name="Value">The integration's saved setting, or else the module's default. Null when there is neither.</param>
/// <param name="Source"><see cref="InputSources.Setting"/> or <see cref="InputSources.Default"/>. Null when there is no value.</param>
/// <param name="Problem">Why the saved setting cannot be used.</param>
public sealed record InputStartingValue(object? Value, string? Source = null, string? Problem = null);

/// <summary>
/// The state of one form: what each field shows, and whether the operator chose it. A value that was left alone is never reported
/// as entered, so the server can say where it came from and a schedule keeps following its setting.
/// </summary>
public sealed class InputFormModel
{
    private readonly Dictionary<string, FieldState> _states = new(StringComparer.Ordinal);
    private readonly List<string> _unknownSaved = [];
    private readonly HashSet<string> _storedSecrets;
    private bool _removeUnknown;

    /// <param name="specification">The inputs to ask for.</param>
    /// <param name="starting">What is used when nothing is entered, by input name.</param>
    /// <param name="saved">What was entered before, for a form that changes something that exists.</param>
    /// <param name="storedSecrets">The secrets that have a value already. The value itself is never known here.</param>
    public InputFormModel(
        InputSpecification specification,
        IReadOnlyDictionary<string, InputStartingValue>? starting = null,
        IReadOnlyDictionary<string, JsonElement>? saved = null,
        IEnumerable<string>? storedSecrets = null)
    {
        _storedSecrets = new HashSet<string>(storedSecrets ?? [], StringComparer.Ordinal);
        Specification = specification.ForOperator();
        foreach (var field in Specification.Fields)
        {
            var start = starting?.GetValueOrDefault(field.Name) ?? new InputStartingValue(field.Default, field.Default is null ? null : InputSources.Default);
            var startText = Readable(field, start.Value);
            var savedText = saved is not null && saved.TryGetValue(field.Name, out var before) ? SavedText(field, before) : null;
            _states[field.Name] = new FieldState(field, start, startText, savedText);
        }

        foreach (var name in saved?.Keys ?? [])
        {
            if (!_states.ContainsKey(name))
                _unknownSaved.Add(name);
        }
    }

    public InputSpecification Specification { get; }

    /// <summary>Raised after every change of a value.</summary>
    public event Action? Changed;

    /// <summary>Saved values for inputs that no longer exist. They cannot be shown as a field.</summary>
    public IReadOnlyList<string> UnknownSaved => _unknownSaved;

    /// <summary>The operator chose to take <see cref="UnknownSaved"/> away.</summary>
    public bool RemovesUnknown => _removeUnknown;

    /// <summary>True when anything would be lost by leaving the form.</summary>
    public bool HasChanges => _removeUnknown || _states.Values.Any(s => s.IsChanged);

    /// <summary>True once the operator tried to send the form. Problems are then shown at every field, not only at those they changed.</summary>
    public bool ShowsAllProblems { get; private set; }

    public bool IsSecretStored(string name) => _storedSecrets.Contains(name);

    public string Text(string name) => _states[name].Text;

    /// <summary>The field shows no value.</summary>
    public bool IsBlank(string name) => _states[name].IsBlank;

    /// <summary>True when both texts mean the same value of an input, for a page that compares with what is saved.</summary>
    public static bool IsSame(InputField field, string? left, string? right) => InputDraft.IsSame(field, left, right);

    public bool IsEntered(string name) => _states[name].IsEntered;

    public InputStartingValue Starting(string name) => _states[name].Starting;

    /// <summary>The starting value as text. Null when there is none.</summary>
    public string? StartingText(string name) => _states[name].StartingText;

    /// <summary>Takes what the operator typed or chose. Choosing the value that would be used anyway still fixes it.</summary>
    public void Enter(string name, string? text)
    {
        var state = _states[name];
        state.Text = text ?? "";
        state.IsEntered = !state.IsBlank;
        state.IsTouched = true;
        Changed?.Invoke();
    }

    /// <summary>Goes back to the setting or default, or to nothing when there is neither.</summary>
    public void UseStarting(string name)
    {
        var state = _states[name];
        state.Text = state.StartingText ?? "";
        state.IsEntered = false;
        state.IsTouched = true;
        Changed?.Invoke();
    }

    public void RemoveUnknown()
    {
        _removeUnknown = true;
        Changed?.Invoke();
    }

    /// <summary>What was sent is now what is saved: nothing would be lost by leaving, and nothing is sent again.</summary>
    public void MarkSaved()
    {
        _storedSecrets.UnionWith(EnteredSecrets().Keys);
        foreach (var state in _states.Values)
            state.MarkSaved();
        if (_removeUnknown)
            _unknownSaved.Clear();
        _removeUnknown = false;
        ShowsAllProblems = false;
        Changed?.Invoke();
    }

    /// <summary>What is wrong with a field now. Null when it can be sent.</summary>
    public string? ProblemOf(string name) => Problem(_states[name]);

    /// <summary>
    /// The problem to show at a field: not before the operator has changed it, or has tried to send the form. It is not held back
    /// until they leave the field, because text that appears then would move the button they are about to press.
    /// </summary>
    public string? VisibleProblemOf(string name)
    {
        var state = _states[name];
        return state.IsTouched || ShowsAllProblems || (state.IsEntered && !state.IsChanged) ? Problem(state) : null;
    }

    /// <summary>
    /// Everything that stops the form from being sent, in the order of the fields. A saved value that no longer fits and was not
    /// touched does not stop it: the rest can still be changed.
    /// </summary>
    public IReadOnlyList<InputProblem> Problems =>
        _states.Values
            .Where(s => !s.IsEntered || s.IsChanged)
            .Select(s => Problem(s) is { } message ? new InputProblem(s.Field.Name, message) : null)
            .OfType<InputProblem>()
            .ToList();

    /// <summary>The labels of required inputs that are still empty, in the order of the fields.</summary>
    public IReadOnlyList<string> Missing =>
        _states.Values.Where(s => !s.IsEntered && Problem(s) is not null).Select(s => s.Field.Label ?? s.Field.Name).ToList();

    /// <summary>Shows every problem. True when there is none.</summary>
    public bool TrySend()
    {
        ShowsAllProblems = true;
        Changed?.Invoke();
        return Problems.Count == 0;
    }

    /// <summary>Only what the operator entered, in the type the server expects. Secrets are not in it: see <see cref="EnteredSecrets"/>.</summary>
    public Dictionary<string, object?> EnteredValues() =>
        _states.Values.Where(s => s.IsEntered && s.Field.Type != InputType.Secret)
            .ToDictionary(s => s.Field.Name, s => Sendable(s), StringComparer.Ordinal);

    /// <summary><see cref="EnteredValues"/> as text, for values that are stored as text.</summary>
    public Dictionary<string, string> EnteredTexts() =>
        EnteredValues().ToDictionary(v => v.Key, v => InputField.ToText(v.Value!), StringComparer.Ordinal);

    /// <summary>
    /// Only what was changed here, with null for a value that was taken away. What the operator did not touch is not named, so
    /// another person's change to it stays.
    /// </summary>
    public Dictionary<string, object?> ChangedValues()
    {
        var changes = _states.Values.Where(s => s.IsChanged && s.Field.Type != InputType.Secret)
            .ToDictionary(s => s.Field.Name, s => s.IsEntered ? Sendable(s) : null, StringComparer.Ordinal);
        foreach (var name in _removeUnknown ? _unknownSaved : [])
            changes.TryAdd(name, null);
        return changes;
    }

    /// <summary>Secrets that were typed here. One that was left empty is not named, and keeps its stored value.</summary>
    public Dictionary<string, string> EnteredSecrets() =>
        _states.Values.Where(s => s.IsEntered && s.Field.Type == InputType.Secret).ToDictionary(s => s.Field.Name, s => s.Text, StringComparer.Ordinal);

    private string? Problem(FieldState state)
    {
        var field = state.Field;
        if (!state.IsEntered)
        {
            return field.Required && state.StartingText is null && !_storedSecrets.Contains(field.Name)
                ? $"{field.Label ?? field.Name} is required."
                : null;
        }

        return field.Type == InputType.Secret ? null : state.Read.Problem;
    }

    /// <summary>
    /// Numbers and yes-or-no as such, everything else as text in the form the server reads. Text that cannot be read is passed on
    /// as it was typed, so the server refuses it instead of receiving something else.
    /// </summary>
    private static object? Sendable(FieldState state) =>
        state.Read.Value is { } value
            ? value is bool or long or decimal or string or InputList ? value : InputField.ToText(value)
            : state.Text;

    private static string? Readable(InputField field, object? value) =>
        value is not null && field.Type != InputType.Secret && field.TryRead(value, out var read, out _) && read is not null
            ? InputField.ToText(read)
            : null;

    /// <summary>A saved value as the operator would type it. One that no longer fits is kept as it is, so that it can be seen and corrected.</summary>
    private static string? SavedText(InputField field, JsonElement saved)
    {
        if (saved.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return Readable(field, saved) ?? (saved.ValueKind == JsonValueKind.String ? saved.GetString() : saved.GetRawText());
    }

    private sealed class FieldState
    {
        private string _firstText;
        private bool _firstEntered;
        private string? _readText;
        private (object? Value, string? Problem) _read;

        public FieldState(InputField field, InputStartingValue starting, string? startingText, string? savedText)
        {
            Field = field;
            Starting = starting;
            StartingText = startingText;
            Text = _firstText = savedText ?? startingText ?? "";
            IsEntered = _firstEntered = !InputDraft.IsBlank(field, savedText);
        }

        public InputField Field { get; }

        public InputStartingValue Starting { get; }

        public string? StartingText { get; }

        public string Text { get; set; }

        public bool IsEntered { get; set; }

        /// <summary>
        /// The text as a value, or what is wrong with it. Kept until the text changes: a page asks for it several times after every
        /// key, and a table can hold hundreds of rows.
        /// </summary>
        public (object? Value, string? Problem) Read
        {
            get
            {
                if (!string.Equals(_readText, Text, StringComparison.Ordinal))
                {
                    _read = Field.TryRead(Text, out var value, out var problem) ? (value, null) : (null, problem!.Message);
                    _readText = Text;
                }

                return _read;
            }
        }

        /// <summary>The text gives no value. A list may hold only blank lines.</summary>
        public bool IsBlank => string.IsNullOrWhiteSpace(Text) || (Field.Type.IsStructured() && Read is (null, null));

        public bool IsTouched { get; set; }

        /// <summary>Compared with what was there before, so that typing something and taking it back is no change.</summary>
        public bool IsChanged => IsEntered != _firstEntered || (IsEntered && !InputDraft.IsSame(Field, Text, _firstText));

        public void MarkSaved()
        {
            // A secret is never kept on the page once it is stored.
            if (Field.Type == InputType.Secret)
            {
                Text = "";
                IsEntered = false;
            }

            _firstText = Text;
            _firstEntered = IsEntered;
            IsTouched = false;
        }
    }
}
