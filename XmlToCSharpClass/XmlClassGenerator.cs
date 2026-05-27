using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XmlToCSharpClass;

public sealed class XmlClassGenerator
{
    private readonly Dictionary<string, ClassDefinition> _classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _elementClassMap = new(StringComparer.Ordinal);
    private string _rootClassName = string.Empty;
    private string _rootXmlName = string.Empty;
    private string _rootXmlNamespace = string.Empty;

    public string GenerateFromFile(string filePath)
    {
        var xmlContent = File.ReadAllText(filePath);
        return Generate(xmlContent);
    }

    public string Generate(string xmlContent)
    {
        _classes.Clear();
        _elementClassMap.Clear();
        _rootClassName = string.Empty;
        _rootXmlName = string.Empty;
        _rootXmlNamespace = string.Empty;

        var document = XDocument.Parse(xmlContent);
        if (document.Root is null)
        {
            throw new InvalidOperationException("XML document has no root element.");
        }

        _rootXmlName = document.Root.Name.LocalName;
        _rootXmlNamespace = document.Root.Name.NamespaceName;
        AnalyzeElement(document.Root, parentClassName: null, isRoot: true);
        return BuildSourceCode();
    }

    private void AnalyzeElement(XElement element, string? parentClassName, bool isRoot)
    {
        var className = GetClassNameForElement(element, parentClassName, isRoot);
        if (isRoot)
        {
            _rootClassName = className;
        }

        var classDefinition = GetOrCreateClass(className);

        var childGroups = element.Elements()
            .GroupBy(GetElementKey, StringComparer.Ordinal)
            .ToList();

        var ambiguousElementNames = childGroups
            .Select(g => g.First().Name.LocalName)
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        var ambiguousAttributeNames = element.Attributes()
            .Where(a => !IsNamespaceDeclaration(a))
            .GroupBy(a => a.Name.LocalName, StringComparer.Ordinal)
            .Where(g => g.Select(a => a.Name.NamespaceName).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var attribute in element.Attributes().Where(a => !IsNamespaceDeclaration(a)))
        {
            AddProperty(classDefinition, new PropertyDefinition
            {
                Name = ToPropertyName(
                    attribute.Name.LocalName,
                    xmlNamespace: attribute.Name.NamespaceName,
                    includeNamespaceSuffix: ambiguousAttributeNames.Contains(attribute.Name.LocalName)),
                XmlName = attribute.Name.LocalName,
                XmlNamespace = attribute.Name.NamespaceName,
                Type = InferType(attribute.Value),
                IsAttribute = true
            });
        }

        var hasChildElements = childGroups.Count > 0;
        var hasDirectText = element.Nodes()
            .Any(n => n is XText text && !string.IsNullOrWhiteSpace(text.Value));

        if (hasDirectText && !hasChildElements)
        {
            classDefinition.HasTextContent = true;
            classDefinition.TextContentType = InferType(element.Value);
            return;
        }

        if (hasDirectText)
        {
            AddProperty(classDefinition, new PropertyDefinition
            {
                Name = "Value",
                XmlName = string.Empty,
                XmlNamespace = string.Empty,
                Type = InferType(element.Value.Trim()),
                IsTextContent = true
            });
        }

        foreach (var group in childGroups)
        {
            var sampleChild = group.First();
            var isCollection = group.Count() > 1;
            var propertyType = GetPropertyType(sampleChild, className, isCollection);

            AddProperty(classDefinition, new PropertyDefinition
            {
                Name = ToPropertyName(
                    sampleChild.Name.LocalName,
                    isCollection,
                    sampleChild.Name.NamespaceName,
                    ambiguousElementNames.Contains(sampleChild.Name.LocalName)),
                XmlName = sampleChild.Name.LocalName,
                XmlNamespace = sampleChild.Name.NamespaceName,
                Type = propertyType,
                IsCollection = isCollection
            });
        }
    }

    private string GetPropertyType(XElement element, string parentClassName, bool isCollection)
    {
        if (IsSimpleLeaf(element))
        {
            var leafType = InferType(element.Value);
            return isCollection ? $"List<{leafType}>" : leafType;
        }

        AnalyzeElement(element, parentClassName, isRoot: false);
        var className = GetClassNameForElement(element, parentClassName, isRoot: false);
        return isCollection ? $"List<{className}>" : className;
    }

    private string GetClassNameForElement(XElement element, string? parentClassName, bool isRoot)
    {
        var mapKey = isRoot
            ? $"|{GetElementKey(element)}|root"
            : $"{parentClassName}|{GetElementKey(element)}";

        if (_elementClassMap.TryGetValue(mapKey, out var existingName))
        {
            return existingName;
        }

        var localClassName = ToPascalCase(element.Name.LocalName);
        var namespaceSuffix = GetNamespaceSuffix(element.Name.NamespaceName);
        var className = isRoot
            ? localClassName
            : string.IsNullOrEmpty(namespaceSuffix)
                ? $"{parentClassName}_{localClassName}"
                : $"{parentClassName}_{localClassName}_{namespaceSuffix}";

        _elementClassMap[mapKey] = className;
        return className;
    }

    private static string GetElementKey(XElement element) =>
        $"{element.Name.NamespaceName}|{element.Name.LocalName}";

    private static string GetNamespaceSuffix(string namespaceUri)
    {
        if (string.IsNullOrEmpty(namespaceUri))
        {
            return string.Empty;
        }

        var trimmedUri = namespaceUri.TrimEnd('/');
        var lastSlash = trimmedUri.LastIndexOf('/');
        var segment = lastSlash >= 0 ? trimmedUri[(lastSlash + 1)..] : trimmedUri;
        return ToPascalCase(segment);
    }

    private static bool IsSimpleLeaf(XElement element) =>
        !element.HasElements &&
        !element.Attributes().Any(a => !IsNamespaceDeclaration(a));

    private ClassDefinition GetOrCreateClass(string className)
    {
        if (_classes.TryGetValue(className, out var existing))
        {
            return existing;
        }

        var created = new ClassDefinition { Name = className };
        _classes[className] = created;
        return created;
    }

    private static void AddProperty(ClassDefinition classDefinition, PropertyDefinition property)
    {
        var existing = classDefinition.Properties.FirstOrDefault(p =>
            p.XmlName == property.XmlName &&
            p.XmlNamespace == property.XmlNamespace &&
            p.IsAttribute == property.IsAttribute &&
            p.IsTextContent == property.IsTextContent);

        if (existing is null)
        {
            classDefinition.Properties.Add(property);
            return;
        }

        existing.Type = MergeTypes(existing.Type, property.Type);
        existing.IsCollection |= property.IsCollection;
    }

    private static string MergeTypes(string left, string right)
    {
        if (left == right)
        {
            return left;
        }

        if (left.StartsWith("List<", StringComparison.Ordinal) &&
            right.StartsWith("List<", StringComparison.Ordinal))
        {
            var leftInner = left[5..^1];
            var rightInner = right[5..^1];
            return $"List<{MergeTypes(leftInner, rightInner)}>";
        }

        return "string";
    }

    private static bool IsNamespaceDeclaration(XAttribute attribute) =>
        attribute.IsNamespaceDeclaration ||
        attribute.Name.LocalName.Equals("xmlns", StringComparison.Ordinal) ||
        attribute.Name.Namespace == XNamespace.Xmlns;

    private static string InferType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "string";
        }

        var trimmed = value.Trim();

        if (bool.TryParse(trimmed, out _))
        {
            return "bool";
        }

        if (int.TryParse(trimmed, out _))
        {
            return "int";
        }

        if (long.TryParse(trimmed, out _))
        {
            return "long";
        }

        if (decimal.TryParse(trimmed, out _))
        {
            return "decimal";
        }

        if (double.TryParse(trimmed, out _))
        {
            return "double";
        }

        if (DateTime.TryParse(trimmed, out _))
        {
            return "DateTime";
        }

        return "string";
    }

    private static string ToPascalCase(string name)
    {
        var cleaned = Regex.Replace(name, @"[^a-zA-Z0-9_]", "_");
        var parts = cleaned.Split('_', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return "Element";
        }

        if (parts.Length == 1 && char.IsUpper(parts[0][0]) && parts[0].Any(char.IsUpper))
        {
            return EscapeKeyword(parts[0]);
        }

        var pascal = string.Concat(parts.Select(part =>
            char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant()));

        return EscapeKeyword(pascal);
    }

    private static string ToPropertyName(
        string name,
        bool isCollection = false,
        string xmlNamespace = "",
        bool includeNamespaceSuffix = false)
    {
        var propertyName = ToPascalCase(name);

        if (includeNamespaceSuffix)
        {
            var namespaceSuffix = GetNamespaceSuffix(xmlNamespace);
            if (!string.IsNullOrEmpty(namespaceSuffix))
            {
                propertyName = $"{propertyName}{namespaceSuffix}";
            }
        }

        return isCollection && !propertyName.EndsWith("s", StringComparison.Ordinal)
            ? $"{propertyName}s"
            : propertyName;
    }

    private static string EscapeKeyword(string identifier) =>
        identifier switch
        {
            "abstract" or "as" or "base" or "bool" or "break" or "byte" or "case" or "catch" or "char" or
            "checked" or "class" or "const" or "continue" or "decimal" or "default" or "delegate" or "do" or
            "double" or "else" or "enum" or "event" or "explicit" or "extern" or "false" or "finally" or "fixed" or
            "float" or "for" or "foreach" or "goto" or "if" or "implicit" or "in" or "int" or "interface" or "internal" or
            "is" or "lock" or "long" or "namespace" or "new" or "null" or "object" or "operator" or "out" or "override" or
            "params" or "private" or "protected" or "public" or "readonly" or "ref" or "return" or "sbyte" or "sealed" or
            "short" or "sizeof" or "stackalloc" or "static" or "string" or "struct" or "switch" or "this" or "throw" or
            "true" or "try" or "typeof" or "uint" or "ulong" or "unchecked" or "unsafe" or "ushort" or "using" or "virtual" or
            "void" or "volatile" or "while" => $"@{identifier}",
            _ => identifier
        };

    private static string EscapeCSharpString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string FormatXmlSerializerAttribute(string attributeName, string xmlName, string xmlNamespace)
    {
        if (string.IsNullOrEmpty(xmlNamespace))
        {
            return $"[{attributeName}(\"{EscapeCSharpString(xmlName)}\")]";
        }

        return $"[{attributeName}(\"{EscapeCSharpString(xmlName)}\", Namespace = \"{EscapeCSharpString(xmlNamespace)}\")]";
    }

    private string BuildSourceCode()
    {
        var source = new StringBuilder();

        source.AppendLine("using System;");
        source.AppendLine("using System.Collections.Generic;");
        source.AppendLine("using System.Xml.Serialization;");
        source.AppendLine();
        source.AppendLine("namespace GeneratedModels");
        source.AppendLine("{");

        foreach (var classDefinition in _classes.Values.OrderBy(c => c.Name))
        {
            WriteClass(source, classDefinition, isRoot: classDefinition.Name == _rootClassName);
        }

        source.AppendLine("}");
        return source.ToString();
    }

    private void WriteClass(StringBuilder source, ClassDefinition classDefinition, bool isRoot)
    {
        source.AppendLine();

        if (isRoot)
        {
            source.AppendLine($"    {FormatXmlSerializerAttribute("XmlRoot", _rootXmlName, _rootXmlNamespace)}");
        }

        source.AppendLine($"    public class {classDefinition.Name}");
        source.AppendLine("    {");

        if (classDefinition.HasTextContent)
        {
            source.AppendLine("        [XmlText]");
            source.AppendLine($"        public {classDefinition.TextContentType} Value {{ get; set; }}");
        }

        foreach (var property in classDefinition.Properties.OrderBy(p => p.IsAttribute ? 0 : 1).ThenBy(p => p.Name))
        {
            WriteProperty(source, property);
        }

        source.AppendLine("    }");
    }

    private static void WriteProperty(StringBuilder source, PropertyDefinition property)
    {
        if (property.IsAttribute)
        {
            source.AppendLine($"        {FormatXmlSerializerAttribute("XmlAttribute", property.XmlName, property.XmlNamespace)}");
        }
        else if (property.IsTextContent)
        {
            source.AppendLine("        [XmlText]");
        }
        else
        {
            source.AppendLine($"        {FormatXmlSerializerAttribute("XmlElement", property.XmlName, property.XmlNamespace)}");
        }

        var defaultValue = property.Type switch
        {
            "string" => " = string.Empty;",
            _ when property.IsCollection || property.Type.StartsWith("List<", StringComparison.Ordinal) => " = new();",
            _ => string.Empty
        };

        source.AppendLine($"        public {property.Type} {property.Name} {{ get; set; }}{defaultValue}");
        source.AppendLine();
    }

    private sealed class ClassDefinition
    {
        public required string Name { get; init; }
        public List<PropertyDefinition> Properties { get; } = [];
        public bool HasTextContent { get; set; }
        public string TextContentType { get; set; } = "string";
    }

    private sealed class PropertyDefinition
    {
        public required string Name { get; init; }
        public required string XmlName { get; init; }
        public string XmlNamespace { get; init; } = string.Empty;
        public required string Type { get; set; }
        public bool IsAttribute { get; init; }
        public bool IsCollection { get; set; }
        public bool IsTextContent { get; init; }
    }
}
