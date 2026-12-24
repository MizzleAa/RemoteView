using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Storage;

/// <summary>
/// JSON settings shared by the stores: camelCase names and enums, nulls omitted, strict nullability,
/// and node polymorphism through a <c>kind</c> discriminator ("folder" / "connection"). Core stays free of JSON attributes.
/// </summary>
internal static class StorageJson
{
    public const string KindProperty = "kind";
    public const string FolderKind = "folder";
    public const string ConnectionKind = "connection";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Parses UTF-8 JSON (a leading BOM is allowed). Returns null when the root is not an object.</summary>
    public static JsonObject? ParseObject(ReadOnlySpan<byte> utf8)
    {
        if (utf8.StartsWith("﻿"u8))
        {
            utf8 = utf8[3..];
        }

        return JsonNode.Parse(utf8, nodeOptions: null, documentOptions: DocumentOptions) as JsonObject;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            IgnoreReadOnlyProperties = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowOutOfOrderMetadataProperties = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ConfigureNodePolymorphism, PutNodeBasePropertiesFirst } },
        };
        options.Converters.Add(new ColorDepthJsonConverter());
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }

    private static void ConfigureNodePolymorphism(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Type != typeof(Node))
        {
            return;
        }

        typeInfo.PolymorphismOptions = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = KindProperty,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization,
            DerivedTypes =
            {
                new JsonDerivedType(typeof(FolderNode), FolderKind),
                new JsonDerivedType(typeof(ConnectionNode), ConnectionKind),
            },
        };
    }

    /// <summary>Writes id, parentId, name, order before the derived node properties (readable files, stable diffs).</summary>
    private static void PutNodeBasePropertiesFirst(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object || typeInfo.Type == typeof(Node) || !typeof(Node).IsAssignableFrom(typeInfo.Type))
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (property.AttributeProvider is MemberInfo member && member.DeclaringType == typeof(Node))
            {
                property.Order = -1;
            }
        }
    }

    /// <summary>Color depth is stored as its bit count (15, 16, 24, 32) and must be one of those.</summary>
    private sealed class ColorDepthJsonConverter : JsonConverter<ColorDepth>
    {
        public override ColorDepth Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var bits) && Enum.IsDefined((ColorDepth)bits))
            {
                return (ColorDepth)bits;
            }

            throw new JsonException("Unsupported color depth.");
        }

        public override void Write(Utf8JsonWriter writer, ColorDepth value, JsonSerializerOptions options) =>
            writer.WriteNumberValue((int)value);
    }
}
