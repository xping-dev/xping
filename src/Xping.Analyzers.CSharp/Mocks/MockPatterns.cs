// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>
/// The mock table (Spec 016 §4), read from the embedded <c>Mocks/mocks.json</c> and validated
/// (§4.4). A broken table is a bug, so it throws rather than reporting.
/// </summary>
internal sealed class MockPatterns
{
    private static readonly Lazy<MockPatterns> Embedded = new(LoadEmbedded);

    private static readonly HashSet<string> RootFields = new(StringComparer.Ordinal) { "libraries", "rows" };

    private static readonly HashSet<string> LibraryFields = new(StringComparer.Ordinal) { "library", "when" };

    private static readonly HashSet<string> RowFields = new(StringComparer.Ordinal)
    {
        "id", "library", "kind", "form", "type", "member", "mocked", "handle", "makes", "partial", "partialWhen",
        "predicate", "target", "returns", "restMany", "callsBase", "needsLink", "until",
    };

    private readonly Dictionary<string, MockLibrary> _libraries;
    private readonly Dictionary<(string Library, string Member), MockRow> _links = [];

    private MockPatterns(IReadOnlyList<MockLibrary> libraries, IReadOnlyList<MockRow> rows)
    {
        Libraries = libraries;
        Rows = rows;
        _libraries = libraries.ToDictionary(l => l.Name, StringComparer.Ordinal);
        foreach (MockRow row in rows.Where(r => r.Kind == MockKind.Link))
            _links[(row.Library, row.Member!)] = row;
    }

    /// <summary>The embedded table.</summary>
    public static MockPatterns Default => Embedded.Value;

    /// <summary>The libraries, in table order.</summary>
    public IReadOnlyList<MockLibrary> Libraries { get; }

    /// <summary>Every row, in table order.</summary>
    public IReadOnlyList<MockRow> Rows { get; }

    /// <summary>The library of that name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The library.</returns>
    public MockLibrary Library(string name) => _libraries[name];

    /// <summary>The link row of a library for a chained call's name, or null.</summary>
    /// <param name="library">The setup's library.</param>
    /// <param name="member">The chained call's name.</param>
    /// <returns>The row, or null.</returns>
    public MockRow? Link(string library, string member) => _links.GetValueOrDefault((library, member));

    /// <summary>Parses and validates a table (§4.4).</summary>
    /// <param name="json">The table's JSON.</param>
    /// <returns>The table.</returns>
    /// <exception cref="InvalidDataException">The table breaks a rule of §4.4.</exception>
    public static MockPatterns Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("libraries", out JsonElement librariesElement)
                || librariesElement.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("rows", out JsonElement rowsElement)
                || rowsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("the table has no \"libraries\" and \"rows\" arrays");
            }

            Fields(root, RootFields, "the table");
            List<MockLibrary> libraries = [.. librariesElement.EnumerateArray().Select(Library)];
            if (libraries.GroupBy(l => l.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
                throw Invalid($"library \"{twice.Key}\" is declared twice");

            List<MockRow> rows = [.. rowsElement.EnumerateArray().Select(Row)];
            Validate(libraries, rows);
            return new MockPatterns(libraries, rows);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("The mock table is not valid: " + e.Message, e);
        }
    }

    private static MockPatterns LoadEmbedded()
    {
        const string name = "Xping.Analyzers.CSharp.Mocks.mocks.json";
        using Stream stream = typeof(MockPatterns).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    private static MockLibrary Library(JsonElement library)
    {
        if (library.ValueKind != JsonValueKind.Object)
            throw Invalid("a library is not an object");
        Fields(library, LibraryFields, "a library");

        string name = Required(library, "library");
        JsonElement when = library.TryGetProperty("when", out JsonElement w) ? w : throw Invalid($"{name}: no \"when\"");
        if (when.ValueKind == JsonValueKind.String && when.GetString() == "always")
            return new MockLibrary(name, null);
        if (when.ValueKind == JsonValueKind.Object
            && when.EnumerateObject().Count() == 1
            && when.TryGetProperty("using", out JsonElement ns)
            && ns.GetString() is { Length: > 0 } namespaceName)
        {
            return new MockLibrary(name, namespaceName);
        }

        throw Invalid($"{name}: \"when\" is neither \"always\" nor {{ \"using\": … }}");
    }

    private static MockRow Row(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object)
            throw Invalid("a row is not an object");
        Fields(row, RowFields, "a row");

        string id = Required(row, "id");
        MockKind kind = Required(row, "kind") switch
        {
            "creation" => MockKind.Creation,
            "partial" => MockKind.Partial,
            "setup" => MockKind.Setup,
            "link" => MockKind.Link,
            "factory" => MockKind.Factory,
            var other => throw Invalid($"{id}: unknown kind \"{other}\""),
        };

        MockForm form = row.TryGetProperty("form", out JsonElement formElement)
            ? formElement.GetString() switch
            {
                "new" => MockForm.New,
                "static" => MockForm.Static,
                "call" => MockForm.Call,
                "wrapperCall" => MockForm.WrapperCall,
                "handleCall" => MockForm.HandleCall,
                "receiverCall" => MockForm.ReceiverCall,
                "option" => MockForm.Option,
                "assignment" => MockForm.Assignment,
                var other => throw Invalid($"{id}: unknown form \"{other}\""),
            }
            : MockForm.None;

        MockedFrom? mocked = row.TryGetProperty("mocked", out JsonElement mockedElement)
            ? mockedElement.GetString() switch
            {
                "typeArg" => MockedFrom.TypeArg,
                "typeArgInner" => MockedFrom.TypeArgInner,
                var other => throw Invalid($"{id}: unknown mocked \"{other}\""),
            }
            : null;

        HandleKind? handle = row.TryGetProperty("handle", out JsonElement handleElement)
            ? handleElement.GetString() switch
            {
                "wrapper" => HandleKind.Wrapper,
                "self" => HandleKind.Self,
                var other => throw Invalid($"{id}: unknown handle \"{other}\""),
            }
            : null;

        string? partialInitializer = null;
        if (row.TryGetProperty("partialWhen", out JsonElement partialWhen))
        {
            if (partialWhen.ValueKind != JsonValueKind.Object
                || partialWhen.EnumerateObject().Count() != 1
                || !partialWhen.TryGetProperty("initializer", out JsonElement initializer)
                || initializer.GetString() is not { Length: > 0 } member)
            {
                throw Invalid($"{id}: \"partialWhen\" is not {{ \"initializer\": … }}");
            }

            partialInitializer = member;
        }

        int? targetLambda = null;
        bool targetReceiver = false;
        bool hasTarget = row.TryGetProperty("target", out JsonElement target);
        if (hasTarget)
        {
            if (target.ValueKind == JsonValueKind.String && target.GetString() == "receiver")
                targetReceiver = true;
            else if (target.ValueKind == JsonValueKind.Object && target.EnumerateObject().Count() == 1 && target.TryGetProperty("lambda", out JsonElement lambda))
                targetLambda = lambda.GetInt32();
            else
                throw Invalid($"{id}: \"target\" is neither \"receiver\" nor {{ \"lambda\": i }}");
        }

        ReturnsKind? returns = null;
        int? returnsIndex = null;
        if (row.TryGetProperty("returns", out JsonElement returnsElement))
        {
            if (returnsElement.ValueKind == JsonValueKind.Number)
            {
                returns = ReturnsKind.Index;
                returnsIndex = returnsElement.GetInt32();
            }
            else
            {
                returns = returnsElement.GetString() switch
                {
                    "none" => ReturnsKind.None,
                    "many" => ReturnsKind.Many,
                    "null" => ReturnsKind.Null,
                    var other => throw Invalid($"{id}: unknown returns \"{other}\""),
                };
            }
        }

        string library = Required(row, "library");
        return new MockRow
        {
            Id = id,
            Library = library,
            Kind = kind,
            Form = form,
            Type = Optional(row, "type"),
            Member = Optional(row, "member"),
            Mocked = mocked,
            Handle = handle,
            Makes = Optional(row, "makes") ?? library,
            Partial = row.TryGetProperty("partial", out JsonElement partial) && partial.GetBoolean(),
            PartialInitializer = partialInitializer,
            Predicate = row.TryGetProperty("predicate", out JsonElement predicate) ? predicate.GetInt32() : null,
            HasTarget = hasTarget,
            TargetLambda = targetLambda,
            TargetReceiver = targetReceiver,
            Returns = returns,
            ReturnsIndex = returnsIndex,
            RestMany = row.TryGetProperty("restMany", out JsonElement restMany) && restMany.GetBoolean(),
            CallsBase = row.TryGetProperty("callsBase", out JsonElement callsBase) && callsBase.GetBoolean(),
            NeedsLink = row.TryGetProperty("needsLink", out JsonElement needsLink) && needsLink.GetBoolean(),
            Until = Optional(row, "until"),
        };
    }

    // §4.4, and the forms each kind is read in (§4.2).
    private static void Validate(List<MockLibrary> libraries, List<MockRow> rows)
    {
        HashSet<string> declared = new(libraries.Select(l => l.Name), StringComparer.Ordinal);
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (MockRow row in rows)
        {
            if (!ids.Add(row.Id))
                throw Invalid($"two rows share the id \"{row.Id}\"");
            if (!declared.Contains(row.Library))
                throw Invalid($"{row.Id}: library \"{row.Library}\" is not declared");
            if (!declared.Contains(row.Makes))
                throw Invalid($"{row.Id}: library \"{row.Makes}\" is not declared");
            if (row.Kind != MockKind.Link && row.Member is null && row.Form != MockForm.New)
                throw Invalid($"{row.Id}: no \"member\"");

            switch (row.Kind)
            {
                case MockKind.Creation:
                    if (row.Mocked is null || row.Handle is null)
                        throw Invalid($"{row.Id}: a creation needs \"mocked\" and \"handle\"");
                    Forms(row, MockForm.New, MockForm.Static, MockForm.Call);
                    break;
                case MockKind.Partial:
                    Forms(row, MockForm.Assignment, MockForm.Option);
                    break;
                case MockKind.Setup:
                    if (!row.HasTarget)
                        throw Invalid($"{row.Id}: a setup needs a \"target\"");
                    Forms(row, MockForm.WrapperCall, MockForm.HandleCall, MockForm.ReceiverCall, MockForm.Static);
                    break;
                case MockKind.Link:
                    if (row.Returns is null && !row.CallsBase)
                        throw Invalid($"{row.Id}: a link needs \"returns\" or \"callsBase\"");
                    if (row.Member is null)
                        throw Invalid($"{row.Id}: no \"member\"");
                    Forms(row, MockForm.None);
                    break;
                case MockKind.Factory:
                    if (row.Mocked is null)
                        throw Invalid($"{row.Id}: a factory needs \"mocked\"");
                    Forms(row, MockForm.Call);
                    break;
            }

            if (row.Form == MockForm.New && row.Type is null)
                throw Invalid($"{row.Id}: a \"new\" form needs a \"type\"");
            if (row.Mocked == MockedFrom.TypeArgInner && row.Type is null)
                throw Invalid($"{row.Id}: \"typeArgInner\" needs a \"type\"");
            if (row.Form == MockForm.Static && row.StaticType is null)
                throw Invalid($"{row.Id}: a \"static\" member is written \"Type.Member\"");
        }
    }

    private static void Forms(MockRow row, params MockForm[] allowed)
    {
        if (!allowed.Contains(row.Form))
            throw Invalid($"{row.Id}: form {row.Form} doesn't fit kind {row.Kind}");
    }

    private static void Fields(JsonElement element, HashSet<string> known, string what)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name))
                throw Invalid($"{what}: unknown field \"{property.Name}\"");
        }
    }

    private static string Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.GetString() is { Length: > 0 } text
            ? text
            : throw Invalid($"a row or library has no \"{name}\"");

    private static string? Optional(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;

    private static InvalidDataException Invalid(string message) => new("The mock table is not valid: " + message);
}

/// <summary>A library of the mock table and when it is in play (§4.3).</summary>
/// <param name="Name">The library.</param>
/// <param name="Using">The namespace a <c>using</c> of which puts it in play; null: always.</param>
internal sealed record MockLibrary(string Name, string? Using);

/// <summary>A row of the mock table (§4.2).</summary>
internal sealed record MockRow
{
    /// <summary>The row's id.</summary>
    public required string Id { get; init; }

    /// <summary>The library whose <c>when</c> gates it.</summary>
    public required string Library { get; init; }

    /// <summary>What it reads.</summary>
    public required MockKind Kind { get; init; }

    /// <summary>How it is written; <see cref="MockForm.None"/> for a link.</summary>
    public required MockForm Form { get; init; }

    /// <summary>A <c>new</c>'s type name, or the outer type argument's for <see cref="MockedFrom.TypeArgInner"/>.</summary>
    public string? Type { get; init; }

    /// <summary>The member as written (<c>Mock.Of</c>, <c>Setup</c>).</summary>
    public string? Member { get; init; }

    /// <summary>Where the mocked or constructed type comes from.</summary>
    public MockedFrom? Mocked { get; init; }

    /// <summary>What the variable holds.</summary>
    public HandleKind? Handle { get; init; }

    /// <summary>The library of the mock a creation makes: the row's own unless it says otherwise.</summary>
    public required string Makes { get; init; }

    /// <summary>The creation is always partial.</summary>
    public bool Partial { get; init; }

    /// <summary>The initializer member that, set to <c>true</c>, makes a creation partial.</summary>
    public string? PartialInitializer { get; init; }

    /// <summary>The argument index of <c>Mock.Of</c>'s predicate.</summary>
    public int? Predicate { get; init; }

    /// <summary>Whether a setup row has a target.</summary>
    public bool HasTarget { get; init; }

    /// <summary>The argument whose lambda body is the configured member.</summary>
    public int? TargetLambda { get; init; }

    /// <summary>The configured member is the receiver the row is chained on.</summary>
    public bool TargetReceiver { get; init; }

    /// <summary>What the row configures as the return, if it says.</summary>
    public ReturnsKind? Returns { get; init; }

    /// <summary>For <see cref="ReturnsKind.Index"/>: the argument.</summary>
    public int? ReturnsIndex { get; init; }

    /// <summary>
    /// For <see cref="ReturnsKind.Index"/>: arguments after the index are further values, so the
    /// call configures many (NSubstitute's <c>Returns(a, b)</c>), not an option such as a delay.
    /// </summary>
    public bool RestMany { get; init; }

    /// <summary>The member runs the real code (§6.4).</summary>
    public bool CallsBase { get; init; }

    /// <summary>A setup that is one only when a link of its library follows it.</summary>
    public bool NeedsLink { get; init; }

    /// <summary>A factory chain's last call (<c>Build&lt;T&gt;()…Create()</c>).</summary>
    public string? Until { get; init; }

    /// <summary>For a <see cref="MockForm.Static"/> row: the type name before the dot.</summary>
    public string? StaticType => Member is { } m && m.LastIndexOf('.') is > 0 and var dot ? m[..dot] : null;

    /// <summary>The invoked name: the member, or for a static row the part after the dot.</summary>
    public string? Name => Member is { } m && m.LastIndexOf('.') is >= 0 and var dot ? m[(dot + 1)..] : Member;

    /// <summary>Whether the row configures a return: an index, <c>many</c> or <c>null</c>.</summary>
    public bool ConfiguresReturn => Returns is ReturnsKind.Index or ReturnsKind.Many or ReturnsKind.Null;
}

/// <summary>A row's kind (§4.2).</summary>
internal enum MockKind
{
    /// <summary>Makes a mock.</summary>
    Creation,

    /// <summary>Marks a mock partial after creation.</summary>
    Partial,

    /// <summary>Starts a setup.</summary>
    Setup,

    /// <summary>A call chained after a setup.</summary>
    Link,

    /// <summary>An AutoFixture construction.</summary>
    Factory,
}

/// <summary>How a row is written (§4.2).</summary>
internal enum MockForm
{
    /// <summary>A link: a call chained on a setup.</summary>
    None,

    /// <summary><c>new T&lt;…&gt;(…)</c>.</summary>
    New,

    /// <summary><c>T.M&lt;…&gt;(…)</c>.</summary>
    Static,

    /// <summary><c>x.M&lt;…&gt;(…)</c> on any receiver.</summary>
    Call,

    /// <summary><c>w.M(…)</c> on a wrapper.</summary>
    WrapperCall,

    /// <summary><c>h.M(…)</c> on a handle.</summary>
    HandleCall,

    /// <summary><c>&lt;call or member on a handle&gt;.M(…)</c>.</summary>
    ReceiverCall,

    /// <summary>A call inside a creation's options lambda.</summary>
    Option,

    /// <summary><c>w.P = value;</c>.</summary>
    Assignment,
}

/// <summary>Where the mocked or constructed type comes from (§4.2).</summary>
internal enum MockedFrom
{
    /// <summary>The first type argument.</summary>
    TypeArg,

    /// <summary>The first type argument's own type argument.</summary>
    TypeArgInner,
}

/// <summary>What a mock's variable holds (§4.2).</summary>
internal enum HandleKind
{
    /// <summary>A wrapper; the handle is its <c>Object</c> or <c>FakedObject</c>.</summary>
    Wrapper,

    /// <summary>The handle itself.</summary>
    Self,
}

/// <summary>What a setup or link configures as the return (§4.2).</summary>
internal enum ReturnsKind
{
    /// <summary>An argument.</summary>
    Index,

    /// <summary>No return.</summary>
    None,

    /// <summary>Several values.</summary>
    Many,

    /// <summary>A <c>null</c> return.</summary>
    Null,
}
