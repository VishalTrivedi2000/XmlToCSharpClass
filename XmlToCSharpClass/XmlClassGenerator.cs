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

        var document = XDocument.Parse(xmlContent);
        if (document.Root is null)
        {
            throw new InvalidOperationException("XML document has no root element.");
        }

        _rootXmlName = document.Root.Name.LocalName;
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

        foreach (var attribute in element.Attributes().Where(a => !IsNamespaceDeclaration(a)))
        {
            AddProperty(classDefinition, new PropertyDefinition
            {
                Name = ToPropertyName(attribute.Name.LocalName),
                XmlName = attribute.Name.LocalName,
                Type = InferType(attribute.Value),
                IsAttribute = true
            });
        }

        var childGroups = element.Elements()
            .GroupBy(e => e.Name.LocalName, StringComparer.Ordinal)
            .ToList();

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
                Name = ToPropertyName(group.Key, isCollection),
                XmlName = group.Key,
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
        var elementName = element.Name.LocalName;
        var mapKey = isRoot
            ? $"|{elementName}|root"
            : $"{parentClassName}|{elementName}";

        if (_elementClassMap.TryGetValue(mapKey, out var existingName))
        {
            return existingName;
        }

        var className = isRoot
            ? ToPascalCase(elementName)
            : $"{parentClassName}_{ToPascalCase(elementName)}";

        _elementClassMap[mapKey] = className;
        return className;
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
        var existing = classDefinition.Properties
            .FirstOrDefault(p => p.XmlName == property.XmlName && p.IsAttribute == property.IsAttribute);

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

        var pascal = string.Concat(parts.Select(part =>
            char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant()));

        return EscapeKeyword(pascal);
    }

    private static string ToPropertyName(string name, bool isCollection = false)
    {
        var propertyName = ToPascalCase(name);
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
            source.AppendLine($"    [XmlRoot(\"{_rootXmlName}\")]");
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
            source.AppendLine($"        [XmlAttribute(\"{property.XmlName}\")]");
        }
        else if (property.IsTextContent)
        {
            source.AppendLine("        [XmlText]");
        }
        else
        {
            source.AppendLine($"        [XmlElement(\"{property.XmlName}\")]");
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
        public required string Type { get; set; }
        public bool IsAttribute { get; init; }
        public bool IsCollection { get; set; }
        public bool IsTextContent { get; init; }
    }
}
