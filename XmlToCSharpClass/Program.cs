using XmlToCSharpClass;

if (args.Length == 0)
{
    Console.WriteLine("Usage: XmlToCSharpClass <path-to-xml-file> [output-file-path]");
    Console.WriteLine();
    Console.WriteLine("Example:");
    Console.WriteLine("  XmlToCSharpClass sample.xml GeneratedClasses.cs");
    return 1;
}

var inputPath = args[0];
if (!File.Exists(inputPath))
{
    Console.Error.WriteLine($"Input file not found: {inputPath}");
    return 1;
}

try
{
    var generator = new XmlClassGenerator();
    var generatedCode = generator.GenerateFromFile(inputPath);

    if (args.Length >= 2)
    {
        var outputPath = args[1];
        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        await File.WriteAllTextAsync(outputPath, generatedCode);
        Console.WriteLine($"Generated C# classes written to: {Path.GetFullPath(outputPath)}");
    }
    else
    {
        Console.WriteLine(generatedCode);
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Failed to generate classes: {ex.Message}");
    return 1;
}
