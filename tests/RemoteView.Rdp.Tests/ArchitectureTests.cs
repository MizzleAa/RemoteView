using System.Reflection;

namespace RemoteView.Rdp.Tests;

/// <summary>MSTSCLib stays inside RemoteView.Rdp; the layer depends on Core only (CLAUDE.md, ARCHITECTURE §2).</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly RdpAssembly = typeof(RdpSessionFactory).Assembly;

    [Fact]
    public void PublicApi_ExposesNoInteropTypes()
    {
        var leaks = RdpAssembly.GetExportedTypes()
            .SelectMany(type => ReferencedTypes(type).Select(referenced => (type, referenced)))
            .Where(pair => pair.referenced.Assembly.GetName().Name == "MSTSCLib")
            .Select(pair => $"{pair.type.FullName} -> {pair.referenced.FullName}")
            .Distinct()
            .ToArray();

        Assert.Empty(leaks);
    }

    [Fact]
    public void PublicApi_IsTheFactoryAndTheViewInterface() =>
        Assert.Equal(
            ["RemoteView.Rdp.IRdpSessionView", "RemoteView.Rdp.RdpSessionFactory"],
            RdpAssembly.GetExportedTypes().Select(type => type.FullName!).Order(StringComparer.Ordinal));

    [Fact]
    public void RdpAssembly_DoesNotReferenceUpperOrSiblingLayers()
    {
        var references = RdpAssembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToArray();

        Assert.Contains("RemoteView.Core", references);
        Assert.Contains("MSTSCLib", references);
        Assert.DoesNotContain(references, name => name is "RemoteView.Infrastructure" or "RemoteView.App" || name.StartsWith("Presentation", StringComparison.Ordinal));
    }

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        const BindingFlags Visible = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        if (type.BaseType is not null)
        {
            yield return type.BaseType;
        }

        foreach (var implemented in type.GetInterfaces())
        {
            yield return implemented;
        }

        foreach (var member in type.GetMembers(Visible))
        {
            var visible = member switch
            {
                MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
                PropertyInfo property => property.GetAccessors(nonPublic: true).Any(a => a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly),
                FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
                EventInfo @event => @event.AddMethod is { } add && (add.IsPublic || add.IsFamily),
                _ => false,
            };
            if (!visible)
            {
                continue;
            }

            switch (member)
            {
                case MethodInfo method:
                    yield return method.ReturnType;
                    foreach (var parameter in method.GetParameters())
                    {
                        yield return parameter.ParameterType;
                    }

                    break;
                case ConstructorInfo constructor:
                    foreach (var parameter in constructor.GetParameters())
                    {
                        yield return parameter.ParameterType;
                    }

                    break;
                case PropertyInfo property:
                    yield return property.PropertyType;
                    break;
                case FieldInfo field:
                    yield return field.FieldType;
                    break;
                case EventInfo @event when @event.EventHandlerType is not null:
                    yield return @event.EventHandlerType;
                    break;
            }
        }
    }
}
