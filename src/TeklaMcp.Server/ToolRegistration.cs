using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using TeklaMcp.Core;

namespace TeklaMcp.Server;

/// <summary>The toolset (<c>TEKLA_MCP_TOOLSETS</c>) of every tool in a <c>[McpServerToolType]</c> class.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ToolsetAttribute : Attribute
{
    public ToolsetAttribute(string name) => Name = name;

    /// <summary>One of <see cref="ToolExposure.AllToolsets"/>.</summary>
    public string Name { get; }
}

/// <summary>
/// The filtered equivalent of <c>WithToolsFromAssembly()</c>: registers the <c>[McpServerTool]</c>
/// methods of this assembly that the operator's switches allow. Filtering happens on the attributes
/// BEFORE a tool exists, so it fails closed: in read-only mode a tool that does not declare
/// <c>ReadOnly = true</c> is never created.
/// </summary>
internal static class ToolRegistration
{
    private static Dictionary<string, Entry> _servedByName =
        new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    internal sealed class Entry
    {
        public Entry(MethodInfo method, McpServerToolAttribute attribute, string toolset)
        {
            Method = method;
            Attribute = attribute;
            Toolset = toolset;
        }

        public MethodInfo Method { get; }
        public McpServerToolAttribute Attribute { get; }
        public string Toolset { get; }
        public string Name => Attribute.Name ?? Method.Name;
        public string FullDescription => Method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? "";
    }

    /// <summary>Every tool method in this assembly. Throws on a tool class without a valid toolset.</summary>
    public static List<Entry> Discover()
    {
        var entries = new List<Entry>();
        foreach (var type in typeof(ToolRegistration).Assembly.GetTypes())
        {
            if (type.GetCustomAttribute<McpServerToolTypeAttribute>() == null) continue;
            var toolset = type.GetCustomAttribute<ToolsetAttribute>()?.Name;
            if (toolset == null || !ToolExposure.AllToolsets.Contains(toolset))
                throw new InvalidOperationException(
                    type.FullName + " needs [Toolset(...)] naming one of: " + string.Join(", ", ToolExposure.AllToolsets) + ".");

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic |
                                     BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var method in type.GetMethods(all))
            {
                var attribute = method.GetCustomAttribute<McpServerToolAttribute>();
                if (attribute == null) continue;
                // Static only: an instance tool would need a per-call target factory, which none uses.
                if (!method.IsStatic)
                    throw new InvalidOperationException(type.FullName + "." + method.Name + ": tool methods must be static.");
                entries.Add(new Entry(method, attribute, toolset));
            }
        }
        return entries;
    }

    /// <summary>The tools to serve: read-only mode keeps <c>ReadOnly = true</c> tools; toolsets null = all.</summary>
    public static List<Entry> Select(List<Entry> discovered, bool readOnly, IReadOnlyList<string>? toolsets) =>
        discovered
            .Where(entry => !readOnly || entry.Attribute.ReadOnly)
            .Where(entry => toolsets == null || toolsets.Contains(entry.Toolset))
            .ToList();

    public static IMcpServerBuilder WithSelectedTools(
        this IMcpServerBuilder builder, IEnumerable<Entry> tools, bool compact = false)
    {
        var list = tools.ToList();
        _servedByName = list.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

        AIJsonSchemaCreateOptions? compactSchema = null;
        if (compact)
        {
            compactSchema = new AIJsonSchemaCreateOptions
            {
                TransformSchemaNode = (_, node) =>
                {
                    if (node is JsonObject obj && obj.ContainsKey("description"))
                        obj.Remove("description");
                    return node;
                },
            };
        }

        foreach (var tool in list)
        {
            var method = tool.Method;
            var description = compact ? ToolExposure.CompactDescription(tool.FullDescription) : null;
            // What WithTools<T>() does for a static method: DI services are resolved per call.
            builder.Services.AddSingleton(services =>
                McpServerTool.Create(method, target: null, new McpServerToolCreateOptions
                {
                    Services = services,
                    Description = description,
                    SchemaCreateOptions = compactSchema,
                }));
        }
        return builder;
    }

    /// <summary>True when <paramref name="name"/> is a served tool whose annotation is not read-only.</summary>
    public static bool IsWriteTool(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        _servedByName.TryGetValue(name.Trim(), out var entry) &&
        !entry.Attribute.ReadOnly;

    /// <summary>Full tool documentation for <c>tekla_describe_tool</c> (issue #48 §5).</summary>
    public static object Describe(string name)
    {
        var key = (name ?? "").Trim();
        if (key.Length == 0 || !_servedByName.TryGetValue(key, out var entry))
        {
            var suggestions = _servedByName.Keys
                .Where(k => key.Length > 0 && k.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(k => k, StringComparer.Ordinal)
                .Take(10)
                .ToList();
            return new
            {
                found = false,
                name = key,
                message = "Tool is not served on this server (unknown name or excluded by read-only/toolset switches).",
                suggestions,
            };
        }

        var parameters = entry.Method.GetParameters()
            .Where(p => p.ParameterType != typeof(ITeklaModelService) && p.ParameterType != typeof(CancellationToken))
            .Select(p => new
            {
                name = p.Name ?? "",
                type = FriendlyTypeName(p.ParameterType),
                required = !p.HasDefaultValue,
                defaultValue = p.HasDefaultValue ? p.DefaultValue : null,
                description = p.GetCustomAttribute<DescriptionAttribute>()?.Description ?? "",
            })
            .ToList();

        return new
        {
            found = true,
            name = entry.Name,
            toolset = entry.Toolset,
            description = entry.FullDescription,
            annotations = new
            {
                readOnly = entry.Attribute.ReadOnly,
                destructive = entry.Attribute.ReadOnly ? false : entry.Attribute.Destructive,
                idempotent = entry.Attribute.ReadOnly ? true : entry.Attribute.Idempotent,
                openWorld = entry.Attribute.OpenWorld,
            },
            parameters,
        };
    }

    private static string FriendlyTypeName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null) return FriendlyTypeName(underlying) + "?";
        if (type.IsGenericType)
        {
            var name = type.Name.Split('`')[0];
            return name + "<" + string.Join(", ", type.GetGenericArguments().Select(FriendlyTypeName)) + ">";
        }
        return type.Name;
    }
}
