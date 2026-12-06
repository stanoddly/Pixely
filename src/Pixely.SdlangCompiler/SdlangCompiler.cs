using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Pixely.ShaderCommon;
using Task = System.Threading.Tasks.Task;

namespace Pixely.SdlangCompiler;

internal enum ResourceType
{
    SampledTexture,
    StorageTexture,
    StorageBuffer,
    Sampler,
    UniformBuffer,
    ReadWriteStorageTexture,
    ReadWriteStorageBuffer
}

// IsUnfilterable marks a sampled texture with [Unfilterable], which WebGPU binds as unfilterable-float.
internal record struct ResourceBinding(string Name, ResourceType Type, int Space, int Index, bool IsUnfilterable = false);

internal sealed record ShaderReflection(
    ShaderStageDto Stage,
    ShaderBindingLayout BindingLayout,
    uint ThreadCountX,
    uint ThreadCountY,
    uint ThreadCountZ,
    List<ResourceBinding> Bindings);

internal enum ShaderSourceKind
{
    Graphics,
    Compute
}

public class ShaderCompilationException(string message) : Exception(message);

public class ShaderBindingValidationException(string message) : Exception(message);

public class SdlangCompiler
{
    private const string GeneratedShaderDirectory = ".generated";
    private static readonly string SlangVersion = GetSlangVersion();
    private static readonly ShaderFormatDto[] AdditionalTargetFormats =
        [ShaderFormatDto.Dxil, ShaderFormatDto.Msl, ShaderFormatDto.Wgsl];
    private static readonly ShaderFormatDto[] TargetFormats =
        [ShaderFormatDto.SpirV, .. AdditionalTargetFormats];

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    // MSBuild batching matched item identities ignoring case, so two spellings of one file compiled once. A case-insensitive
    // file system would otherwise compile them concurrently into the same outputs.
    internal static readonly StringComparer InputPathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly string _slangCompilerPath;
    private readonly TaskLoggingHelper _log;
    // Shaders compile concurrently, and TaskLoggingHelper is not documented as safe to call from several threads at once.
    private readonly Lock _logLock = new();
    // Waiting for slangc holds no thread, so nothing else bounds how many processes the concurrent compiles start.
    private readonly SemaphoreSlim _slangProcessSlots;

    private static readonly Dictionary<ShaderFormatDto, string> TargetsWithExtensions = new()
    {
        { ShaderFormatDto.SpirV, "spv" },
        { ShaderFormatDto.Dxil, "dxil" },
        { ShaderFormatDto.Msl, "metal" },
        { ShaderFormatDto.Wgsl, "wgsl" }
    };

    /// <param name="slangCompilerPath">Path to the slangc executable to compile shaders with.</param>
    /// <param name="log">MSBuild logger of the hosting task. Console output must not be used here: MSBuild redirects a task host's stdout and stderr into pipes that nothing reads, so a full pipe blocks the build forever.</param>
    public SdlangCompiler(string slangCompilerPath, TaskLoggingHelper log)
    {
        if (!File.Exists(slangCompilerPath))
        {
            throw new FileNotFoundException($"slangc compiler not found at {slangCompilerPath}");
        }

        _slangCompilerPath = slangCompilerPath;
        _log = log;
        _slangProcessSlots = new SemaphoreSlim(Environment.ProcessorCount, Environment.ProcessorCount);
    }

    private static string GetSlangVersion()
    {
        AssemblyMetadataAttribute? attribute = typeof(SdlangCompiler).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "SlangVersion");

        return attribute?.Value ?? throw new InvalidOperationException("SlangVersion not found in assembly metadata");
    }

    public void Compile(string[] filenames, bool force)
    {
        if (filenames.Length == 0)
        {
            throw new ShaderCompilationException("No filenames provided");
        }

        FileInfo[] files = filenames.Select(filename => new FileInfo(filename)).DistinctBy(file => file.FullName, InputPathComparer).ToArray();
        FileInfo? missingFile = files.FirstOrDefault(file => !file.Exists);
        if (missingFile != null)
        {
            throw new ShaderCompilationException($"File {missingFile.FullName} does not exist");
        }

        // The thread pool runs the compiles, so their continuations never need the thread blocked in Wait, whatever
        // synchronization context the host installed.
        Task compilation = Task.Run(() => Task.WhenAll(files.Select(file => CompileShaderAsync(file, force))));
        try
        {
            compilation.Wait();
        }
        catch (AggregateException failure) when (failure.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Throw(failure.InnerExceptions[0]);
        }

        // A shader deletes its metadata before replacing its outputs, and a cleanup in between would remove those outputs as
        // obsolete. So every output directory is cleaned once, after all shaders compiled. A failed compile skips it, so a
        // cleanup error cannot hide the compile error, and the next successful build removes the obsolete outputs.
        foreach (DirectoryInfo sourceDirectory in files.Select(file => file.Directory!).DistinctBy(directory => directory.FullName, PathComparer))
        {
            CleanupGeneratedFiles(sourceDirectory, new DirectoryInfo(Path.Combine(sourceDirectory.FullName, GeneratedShaderDirectory)));
        }
    }

    // TODO: the hash reads the sources after slangc compiled them, so a source saved during the compile records its new hash next to
    // outputs of the old content, and the next build skips it. Hash before compiling and fail when the hash after differs; the
    // dependency list is known only after slangc runs, so the hash before covers only the main source.
    private static string CalculateSourceHash(FileInfo filePath, IEnumerable<string> sourceDependencies)
    {
        using IncrementalHash sourceHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sourceHash.AppendData(CompilerConfigurationHash);
        Span<byte> pathLength = stackalloc byte[sizeof(int)];

        foreach (string sourceDependency in sourceDependencies)
        {
            byte[] dependencyPath = Encoding.UTF8.GetBytes(sourceDependency);
            BinaryPrimitives.WriteInt32LittleEndian(pathLength, dependencyPath.Length);
            sourceHash.AppendData(pathLength);
            sourceHash.AppendData(dependencyPath);

            FileInfo dependencyFile = ResolveSourceDependency(filePath, sourceDependency);
            using FileStream stream = dependencyFile.OpenRead();
            sourceHash.AppendData(SHA256.HashData(stream));
        }

        byte[] hash = sourceHash.GetHashAndReset();
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static FileInfo ResolveSourceDependency(FileInfo filePath, string sourceDependency)
    {
        string platformPath = sourceDependency.Replace('/', Path.DirectorySeparatorChar);
        string dependencyPath = Path.IsPathRooted(platformPath)
            ? platformPath
            : Path.Combine(filePath.Directory!.FullName, platformPath);
        return new FileInfo(Path.GetFullPath(dependencyPath));
    }

    private static string GetTargetString(ShaderFormatDto format) => format switch
    {
        ShaderFormatDto.SpirV => "spirv",
        ShaderFormatDto.Dxil => "dxil",
        ShaderFormatDto.Msl => "metal",
        ShaderFormatDto.Wgsl => "wgsl",
        _ => throw new ArgumentException($"Unsupported shader format: {format}")
    };

    // SDL GPU expects the Vulkan binding of a resource to be its D3D register index and its descriptor
    // set to be the register space, and a sampled texture to share the binding of its sampler, which is
    // one combined image sampler descriptor. Slang only assumes that mapping when every register class
    // has a shift, so a zero shift for each class states the mapping the shaders already rely on. Without
    // it Slang warns about every register that has no explicit Vulkan binding, and about the texture and
    // its sampler landing on the same slot.
    private static readonly string[] VulkanBindingShifts =
    [
        "-fvk-b-shift", "0", "all",
        "-fvk-t-shift", "0", "all",
        "-fvk-s-shift", "0", "all",
        "-fvk-u-shift", "0", "all"
    ];

    // Slang compiles SV_InstanceID and SV_VertexID as Direct3D defines them, so for SPIR-V and Metal it subtracts the draw's
    // first instance and vertex, and SPIR-V needs Vulkan's shaderDrawParameters to read them. Draws have no base vertex or
    // first instance, so the Vulkan semantics read the same index. DXC rejects them and WGSL never subtracts.
    private static readonly string[] VulkanSystemValueDefines =
    [
        "-DSV_InstanceID=SV_VulkanInstanceID",
        "-DSV_VertexID=SV_VulkanVertexID"
    ];

    // Slang exports every SPIR-V entry point as "main" unless told to keep the source name. Keeping it makes
    // the generated entry point the source entry point for every target.
    private static readonly Dictionary<ShaderFormatDto, List<string>> CommandLineOptions = new()
    {
        { ShaderFormatDto.SpirV, ["-fvk-use-entrypoint-name", .. VulkanSystemValueDefines] },
        { ShaderFormatDto.Dxil, ["-profile", "sm_6_0"] },
        { ShaderFormatDto.Msl, [.. VulkanSystemValueDefines] },
        { ShaderFormatDto.Wgsl, [] }
    };

    // Bump whenever a rewrite of the slangc output changes, such as the Metal buffer or WGSL rewrites, so cached outputs are rewritten.
    private const int OutputRewriteVersion = 3;

    // The directory of the Slang files Pixely ships beside the compiler, such as pixely.slang, on every include path.
    private static readonly string BuiltInIncludeDirectory = Path.Combine(Path.GetDirectoryName(typeof(SdlangCompiler).Assembly.Location)!, "include");

    // Part of every source hash, so outputs that other options, an older output rewrite or other built-in includes produced are compiled
    // again. The built-in includes count here by their contents rather than as source dependencies, whose paths are recorded relative to
    // the shader and would differ with every package location.
    private static readonly byte[] CompilerConfigurationHash = CalculateCompilerConfigurationHash(BuiltInIncludeDirectory);

    internal static byte[] CalculateCompilerConfigurationHash(string builtInIncludeDirectory) => SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",
        VulkanBindingShifts.Concat(CommandLineOptions.SelectMany(options => options.Value.Prepend(options.Key.ToString())))
            .Append($"output rewrite {OutputRewriteVersion}")
            .Concat(Directory.GetFiles(builtInIncludeDirectory).Order(StringComparer.Ordinal).Select(file => $"{Path.GetFileName(file)}\n{File.ReadAllText(file)}")))));

    private async Task<(FileInfo dependencyFile, ShaderReflection reflection, List<ShaderInstanceDto> shaderInstances)> CompileTargetsAsync(
        FileInfo filePath,
        DirectoryInfo tempDir,
        string entryPoint,
        string outputName)
    {
        FileInfo reflectionFile = new FileInfo(Path.Combine(tempDir.FullName, $"{outputName}.reflection.json"));
        FileInfo dependencyFile = new FileInfo(Path.Combine(tempDir.FullName, $"{outputName}.dependencies.d"));

        ShaderInstanceDto spirVShader = await CompileTargetAsync(
            filePath,
            tempDir,
            ShaderFormatDto.SpirV,
            entryPoint,
            outputName,
            reflectionFile,
            dependencyFile);

        // The SPIR-V compile is the one that reflects, and the WGSL target is rewritten from that reflection.
        ShaderReflection reflection = ParseReflectionData(reflectionFile, entryPoint);
        ShaderInstanceDto[] additionalShaders = await Task.WhenAll(AdditionalTargetFormats.Select(format =>
            CompileTargetAsync(filePath, tempDir, format, entryPoint, outputName, reflection: reflection)));

        return (dependencyFile, reflection, [spirVShader, .. additionalShaders]);
    }

    private async Task<ShaderInstanceDto> CompileTargetAsync(
        FileInfo filePath,
        DirectoryInfo outputDir,
        ShaderFormatDto format,
        string entryPoint,
        string outputName,
        FileInfo? reflectionFile = null,
        FileInfo? dependencyFile = null,
        ShaderReflection? reflection = null)
    {
        string target = GetTargetString(format);
        string extension = TargetsWithExtensions[format];
        FileInfo outputFile = new FileInfo(Path.Combine(outputDir.FullName, $"{outputName}.{extension}"));
        List<string> args =
        [
            filePath.FullName,
            .. VulkanBindingShifts,
            "-I", BuiltInIncludeDirectory,
            "-target", target
        ];
        args.AddRange(CommandLineOptions[format]);
        args.AddRange(["-entry", entryPoint]);
        args.AddRange(["-o", outputFile.FullName]);
        if (reflectionFile != null && dependencyFile != null)
        {
            args.AddRange(["-reflection-json", reflectionFile.FullName]);
            args.AddRange(["-depfile", dependencyFile.FullName]);
        }

        await ExecuteSlangAsync(args, $"{format} shader compilation");
        if (format == ShaderFormatDto.SpirV)
        {
            ThrowIfReadsDrawParameters(outputFile, filePath, entryPoint);
        }
        else if (format == ShaderFormatDto.Msl)
        {
            NormalizeMetalBufferBindings(outputFile);
        }
        else if (format == ShaderFormatDto.Wgsl)
        {
            NormalizeWebGpuBindings(outputFile, reflection!.Stage, reflection.Bindings);
            // The location removal runs first, so a member that loses its @location also loses its @interpolate.
            string wgsl = RemoveWebGpuLocationOutsideStageInterface(File.ReadAllText(outputFile.FullName));
            wgsl = RemoveWebGpuInterpolationWithoutLocation(wgsl);
            File.WriteAllText(outputFile.FullName, AddWebGpuUnfilterableTextureDirectives(wgsl, reflection.Bindings));
        }

        return new ShaderInstanceDto(format, outputFile.Name, entryPoint);
    }

    // The system value defines match only the exact spelling, while Slang reads semantics in any case, and the base vertex,
    // base instance and draw index need shaderDrawParameters as well, which Pixely does not request.
    private static void ThrowIfReadsDrawParameters(FileInfo outputFile, FileInfo filePath, string entryPoint)
    {
        if (SpirVCapabilities.Read(outputFile.FullName).Contains(SpirVCapabilities.DrawParameters))
        {
            throw new ShaderCompilationException(
                $"Entry point '{entryPoint}' in {filePath.Name} reads the draw's base vertex, base instance or draw index, " +
                "which needs Vulkan's shaderDrawParameters. Write SV_VertexID and SV_InstanceID in exactly this case.");
        }
    }

    private async Task<ShaderSourceKind> DiscoverShaderAsync(
        FileInfo filePath,
        DirectoryInfo tempDir)
    {
        FileInfo reflectionFile = new FileInfo(Path.Combine(tempDir.FullName, "discovery.reflection.json"));
        List<string> args =
        [
            filePath.FullName,
            .. VulkanBindingShifts,
            "-I", BuiltInIncludeDirectory,
            "-target", "spirv",
            "-no-codegen",
            "-reflection-json", reflectionFile.FullName
        ];

        await ExecuteSlangAsync(args, "Shader discovery");
        return ParseDiscoveryReflection(reflectionFile);
    }

    private async Task ExecuteSlangAsync(List<string> args, string operation)
    {
        LogMessage($"Executing {operation.ToLowerInvariant()}: {_slangCompilerPath} {string.Join(" ", args)}");

        Process process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _slangCompilerPath,
                Arguments = string.Join(" ", args.Select(arg => arg.Contains(' ') ? $"\"{arg}\"" : arg)),
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };

        string standardOutput;
        string standardError;
        await _slangProcessSlots.WaitAsync();
        try
        {
            process.Start();
            process.StandardInput.Close();
            // Read both streams concurrently so slangc cannot block on a full pipe while the other is drained.
            Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            standardOutput = await standardOutputTask;
            standardError = await standardErrorTask;
        }
        finally
        {
            _slangProcessSlots.Release();
        }

        if (!string.IsNullOrWhiteSpace(standardOutput))
        {
            LogMessage(standardOutput.Trim());
        }

        if (process.ExitCode != 0)
        {
            string diagnostic = string.IsNullOrWhiteSpace(standardError)
                ? "Slang did not provide an error message."
                : standardError.Trim();
            throw new ShaderCompilationException(
                $"{operation} failed with exit code {process.ExitCode}:{Environment.NewLine}{diagnostic}");
        }

        if (!string.IsNullOrWhiteSpace(standardError))
        {
            lock (_logLock)
            {
                _log.LogWarning(standardError.Trim());
            }
        }
    }

    private void LogMessage(string message)
    {
        lock (_logLock)
        {
            _log.LogMessage(MessageImportance.Low, message);
        }
    }

    private static ShaderSourceKind ParseDiscoveryReflection(FileInfo reflectionFile)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(reflectionFile.FullName));
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("entryPoints", out JsonElement entryPointsElement))
        {
            throw new ShaderCompilationException("Shader source does not declare an entry point.");
        }

        List<JsonElement> entryPoints = entryPointsElement.EnumerateArray().ToList();
        List<JsonElement> computeEntryPoints = entryPoints.Where(entry => GetEntryPointStage(entry) == ShaderStageDto.Compute).ToList();
        List<JsonElement> vertexEntryPoints = entryPoints.Where(entry => GetEntryPointStage(entry) == ShaderStageDto.Vertex).ToList();
        List<JsonElement> fragmentEntryPoints = entryPoints.Where(entry => GetEntryPointStage(entry) == ShaderStageDto.Fragment).ToList();

        if (computeEntryPoints.Count > 0)
        {
            if (entryPoints.Count != 1 || computeEntryPoints.Count != 1)
            {
                throw new ShaderCompilationException("A compute shader source must declare exactly one compute entry point.");
            }

            ValidateEntryPointName(computeEntryPoints[0], "computeMain");
            return ShaderSourceKind.Compute;
        }

        if (vertexEntryPoints.Count != 1)
        {
            throw new ShaderCompilationException(
                $"Graphics shader program must declare exactly one vertex entry point; found {vertexEntryPoints.Count}.");
        }

        if (fragmentEntryPoints.Count != 1)
        {
            throw new ShaderCompilationException(
                $"Graphics shader program must declare exactly one fragment entry point; found {fragmentEntryPoints.Count}.");
        }

        if (entryPoints.Count != 2)
        {
            throw new ShaderCompilationException("Graphics shader program contains unsupported additional entry points.");
        }

        JsonElement vertexEntryPoint = vertexEntryPoints[0];
        JsonElement fragmentEntryPoint = fragmentEntryPoints[0];
        ValidateEntryPointName(vertexEntryPoint, "vertexMain");
        ValidateEntryPointName(fragmentEntryPoint, "fragmentMain");

        JsonElement vertexOutputType = GetVertexOutputType(vertexEntryPoint);
        ValidatePositionField(vertexOutputType);
        JsonElement fragmentInputType = GetFragmentInputType(fragmentEntryPoint);
        ValidateGraphicsInterface(vertexOutputType, fragmentInputType);
        return ShaderSourceKind.Graphics;
    }

    private static ShaderStageDto GetEntryPointStage(JsonElement entryPoint)
    {
        string? stage = entryPoint.TryGetProperty("stage", out JsonElement stageElement)
            ? stageElement.GetString()?.ToLowerInvariant()
            : null;
        return stage switch
        {
            "vertex" => ShaderStageDto.Vertex,
            "fragment" or "pixel" => ShaderStageDto.Fragment,
            "compute" => ShaderStageDto.Compute,
            _ => throw new ShaderCompilationException($"Unknown shader stage '{stage}'.")
        };
    }

    private static void ValidateEntryPointName(JsonElement entryPoint, string expectedName)
    {
        string? actualName = entryPoint.TryGetProperty("name", out JsonElement nameElement)
            ? nameElement.GetString()
            : null;
        if (actualName != expectedName)
        {
            throw new ShaderCompilationException(
                $"{GetEntryPointStage(entryPoint)} entry point must be named '{expectedName}', but found '{actualName}'.");
        }
    }

    private static JsonElement GetVertexOutputType(JsonElement vertexEntryPoint)
    {
        if (!vertexEntryPoint.TryGetProperty("result", out JsonElement result) ||
            !result.TryGetProperty("type", out JsonElement resultType) ||
            !IsStructureType(resultType))
        {
            throw new ShaderCompilationException("Vertex entry point 'vertexMain' must return a named structure.");
        }

        return resultType;
    }

    private static JsonElement GetFragmentInputType(JsonElement fragmentEntryPoint)
    {
        if (!fragmentEntryPoint.TryGetProperty("parameters", out JsonElement parameters))
        {
            throw new ShaderCompilationException(
                "Fragment entry point 'fragmentMain' must have exactly one varying-input parameter.");
        }

        if (parameters.GetArrayLength() != 1 ||
            !parameters[0].TryGetProperty("type", out JsonElement inputType) ||
            !IsStructureType(inputType))
        {
            throw new ShaderCompilationException(
                "Fragment entry point 'fragmentMain' must have exactly one varying-input structure parameter.");
        }

        return inputType;
    }

    private static bool IsStructureType(JsonElement type)
    {
        return type.TryGetProperty("kind", out JsonElement kind) && kind.GetString() == "struct" &&
            type.TryGetProperty("name", out JsonElement name) && !string.IsNullOrEmpty(name.GetString());
    }

    private static void ValidateGraphicsInterface(JsonElement vertexOutputType, JsonElement fragmentInputType)
    {
        if (AreInterfaceTypesEquivalent(vertexOutputType, fragmentInputType))
        {
            return;
        }

        throw new ShaderCompilationException(
            "Fragment entry point 'fragmentMain' must consume the complete structure returned by " +
            $"'vertexMain'.{Environment.NewLine}" +
            $"Expected:{Environment.NewLine}{DescribeInterface(vertexOutputType)}{Environment.NewLine}" +
            $"Actual:{Environment.NewLine}{DescribeInterface(fragmentInputType)}");
    }

    private static bool AreInterfaceTypesEquivalent(JsonElement expected, JsonElement actual)
    {
        string? expectedKind = expected.TryGetProperty("kind", out JsonElement expectedKindElement)
            ? expectedKindElement.GetString()
            : null;
        string? actualKind = actual.TryGetProperty("kind", out JsonElement actualKindElement)
            ? actualKindElement.GetString()
            : null;
        if (expectedKind != actualKind)
        {
            return false;
        }

        switch (expectedKind)
        {
            case "scalar":
                return GetOptionalString(expected, "scalarType") == GetOptionalString(actual, "scalarType");
            case "vector":
            case "array":
                return GetOptionalInt32(expected, "elementCount") == GetOptionalInt32(actual, "elementCount") &&
                    expected.TryGetProperty("elementType", out JsonElement expectedElementType) &&
                    actual.TryGetProperty("elementType", out JsonElement actualElementType) &&
                    AreInterfaceTypesEquivalent(expectedElementType, actualElementType);
            case "matrix":
                return GetOptionalInt32(expected, "rowCount") == GetOptionalInt32(actual, "rowCount") &&
                    GetOptionalInt32(expected, "columnCount") == GetOptionalInt32(actual, "columnCount") &&
                    expected.TryGetProperty("elementType", out JsonElement expectedMatrixElementType) &&
                    actual.TryGetProperty("elementType", out JsonElement actualMatrixElementType) &&
                    AreInterfaceTypesEquivalent(expectedMatrixElementType, actualMatrixElementType);
            case "struct":
                return AreInterfaceFieldsEquivalent(expected, actual);
            default:
                return false;
        }
    }

    private static bool AreInterfaceFieldsEquivalent(JsonElement expected, JsonElement actual)
    {
        if (!expected.TryGetProperty("fields", out JsonElement expectedFields) ||
            !actual.TryGetProperty("fields", out JsonElement actualFields) ||
            expectedFields.GetArrayLength() != actualFields.GetArrayLength())
        {
            return false;
        }

        for (int index = 0; index < expectedFields.GetArrayLength(); index++)
        {
            JsonElement expectedField = expectedFields[index];
            JsonElement actualField = actualFields[index];
            if (GetOptionalString(expectedField, "name") != GetOptionalString(actualField, "name") ||
                !string.Equals(
                    GetOptionalString(expectedField, "semanticName"),
                    GetOptionalString(actualField, "semanticName"),
                    StringComparison.OrdinalIgnoreCase) ||
                GetOptionalInt32(expectedField, "semanticIndex", 0) !=
                    GetOptionalInt32(actualField, "semanticIndex", 0) ||
                !expectedField.TryGetProperty("type", out JsonElement expectedFieldType) ||
                !actualField.TryGetProperty("type", out JsonElement actualFieldType) ||
                !AreInterfaceTypesEquivalent(expectedFieldType, actualFieldType))
            {
                return false;
            }
        }

        return true;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out JsonElement property) ? property.GetString() : null;
    }

    private static int GetOptionalInt32(JsonElement element, string propertyName, int defaultValue = -1)
    {
        return element.TryGetProperty(propertyName, out JsonElement property)
            ? property.GetInt32()
            : defaultValue;
    }

    private static string DescribeInterface(JsonElement type)
    {
        if (!type.TryGetProperty("fields", out JsonElement fields))
        {
            return "  <not a structure>";
        }

        return string.Join(
            Environment.NewLine,
            fields.EnumerateArray().Select(field =>
            {
                string fieldType = field.TryGetProperty("type", out JsonElement reflectedType)
                    ? DescribeInterfaceType(reflectedType)
                    : "unknown";
                string fieldName = GetOptionalString(field, "name") ?? "<unnamed>";
                string? semanticName = GetOptionalString(field, "semanticName");
                int semanticIndex = GetOptionalInt32(field, "semanticIndex", 0);
                string semantic = semanticName == null
                    ? string.Empty
                    : $" : {semanticName}{(semanticIndex == 0 ? string.Empty : semanticIndex)}";
                return $"  {fieldType} {fieldName}{semantic}";
            }));
    }

    private static string DescribeInterfaceType(JsonElement type)
    {
        string? kind = GetOptionalString(type, "kind");
        switch (kind)
        {
            case "scalar":
                return DescribeScalarType(GetOptionalString(type, "scalarType"));
            case "vector":
                return type.TryGetProperty("elementType", out JsonElement vectorElementType)
                    ? $"{DescribeInterfaceType(vectorElementType)}{GetOptionalInt32(type, "elementCount")}"
                    : "vector";
            case "matrix":
                return type.TryGetProperty("elementType", out JsonElement matrixElementType)
                    ? $"{DescribeInterfaceType(matrixElementType)}{GetOptionalInt32(type, "rowCount")}x" +
                        GetOptionalInt32(type, "columnCount")
                    : "matrix";
            case "array":
                return type.TryGetProperty("elementType", out JsonElement arrayElementType)
                    ? $"{DescribeInterfaceType(arrayElementType)}[{GetOptionalInt32(type, "elementCount")}]"
                    : "array";
            case "struct":
                return GetOptionalString(type, "name") ?? "struct";
            default:
                return kind ?? "unknown";
        }
    }

    private static string DescribeScalarType(string? scalarType)
    {
        return scalarType switch
        {
            "float16" => "half",
            "float32" => "float",
            "float64" => "double",
            "int32" => "int",
            "uint32" => "uint",
            "bool" => "bool",
            _ => scalarType ?? "unknown"
        };
    }

    private static void ValidatePositionField(JsonElement vertexOutputType)
    {
        if (!vertexOutputType.TryGetProperty("fields", out JsonElement fields))
        {
            throw new ShaderCompilationException(
                "Vertex output structure must contain 'float4 Position : SV_Position' as its first field.");
        }

        List<JsonElement> positionFields = fields.EnumerateArray()
            .Where(field =>
                field.TryGetProperty("semanticName", out JsonElement semanticName) &&
                string.Equals(semanticName.GetString(), "SV_POSITION", StringComparison.OrdinalIgnoreCase))
            .ToList();
        bool positionIsFirst = fields.GetArrayLength() > 0 &&
            fields[0].TryGetProperty("semanticName", out JsonElement firstSemanticName) &&
            string.Equals(firstSemanticName.GetString(), "SV_POSITION", StringComparison.OrdinalIgnoreCase);
        bool hasValidPosition = positionFields.Count == 1 &&
            positionFields[0].TryGetProperty("type", out JsonElement positionType) &&
            IsFloat4(positionType) &&
            (!positionFields[0].TryGetProperty("semanticIndex", out JsonElement semanticIndex) ||
                semanticIndex.GetInt32() == 0);
        if (!positionIsFirst || !hasValidPosition)
        {
            throw new ShaderCompilationException(
                "Vertex output structure must contain 'float4 Position : SV_Position' exactly once and as its first field.");
        }
    }

    private static bool IsFloat4(JsonElement type)
    {
        return type.TryGetProperty("kind", out JsonElement kind) && kind.GetString() == "vector" &&
            type.TryGetProperty("elementCount", out JsonElement elementCount) && elementCount.GetInt32() == 4 &&
            type.TryGetProperty("elementType", out JsonElement elementType) &&
            elementType.TryGetProperty("kind", out JsonElement elementKind) && elementKind.GetString() == "scalar" &&
            elementType.TryGetProperty("scalarType", out JsonElement scalarType) && scalarType.GetString() == "float32";
    }

    private static List<string> ReadSourceDependencies(FileInfo filePath, FileInfo dependencyFile)
    {
        HashSet<string> sourceDependencies = new HashSet<string>(StringComparer.Ordinal);
        string sourceDirectoryPath = ResolvePhysicalPath(filePath.Directory!);
        string builtInIncludeDirectoryPath = ResolvePhysicalPath(new DirectoryInfo(BuiltInIncludeDirectory));

        foreach (string statement in File.ReadLines(dependencyFile.FullName))
        {
            int separatorIndex = FindDependencySeparator(statement);
            if (separatorIndex < 0)
            {
                throw new ShaderCompilationException($"Invalid dependency statement: {statement}");
            }

            foreach (string dependency in ParseDependencyPaths(statement.AsSpan(separatorIndex + 1)))
            {
                string absolutePath = ResolvePhysicalPath(new FileInfo(Path.GetFullPath(dependency)));
                // The compiler configuration hash covers the built-in includes.
                if (PathComparer.Equals(ResolvePhysicalPath(new FileInfo(absolutePath).Directory!), builtInIncludeDirectoryPath))
                {
                    continue;
                }

                string relativePath = Path.GetRelativePath(sourceDirectoryPath, absolutePath);
                string normalizedPath = relativePath.Replace(Path.DirectorySeparatorChar, '/');
                sourceDependencies.Add(normalizedPath);
            }
        }

        string normalizedInputPath = Path.GetRelativePath(sourceDirectoryPath, ResolvePhysicalPath(filePath))
            .Replace(Path.DirectorySeparatorChar, '/');
        if (!sourceDependencies.Contains(normalizedInputPath))
        {
            throw new ShaderCompilationException(
                $"Dependency output for {filePath.FullName} does not contain the input shader");
        }

        return sourceDependencies.Order(StringComparer.Ordinal).ToList();
    }

    private static string ResolvePhysicalPath(FileSystemInfo fileSystemInfo)
    {
        DirectoryInfo? parent = fileSystemInfo switch
        {
            FileInfo file => file.Directory,
            DirectoryInfo directory => directory.Parent,
            _ => throw new ArgumentException($"Unsupported file system entry: {fileSystemInfo.GetType().FullName}", nameof(fileSystemInfo))
        };
        if (parent is null)
        {
            return fileSystemInfo.FullName;
        }

        FileSystemInfo? target = fileSystemInfo.ResolveLinkTarget(returnFinalTarget: true);
        return target is not null ? ResolvePhysicalPath(target) : Path.Combine(ResolvePhysicalPath(parent), fileSystemInfo.Name);
    }

    private static int FindDependencySeparator(string statement)
    {
        bool escaped = false;
        for (int index = 0; index < statement.Length; index++)
        {
            char character = statement[index];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (character == '\\')
            {
                escaped = true;
                continue;
            }

            if (character == ':')
            {
                return index;
            }
        }

        return -1;
    }

    private static List<string> ParseDependencyPaths(ReadOnlySpan<char> dependencyList)
    {
        List<string> dependencies = new List<string>();
        StringBuilder dependency = new StringBuilder();

        for (int index = 0; index < dependencyList.Length; index++)
        {
            char character = dependencyList[index];
            if (character == '\\')
            {
                if (++index >= dependencyList.Length)
                {
                    throw new ShaderCompilationException("Dependency path ends with an escape character");
                }

                dependency.Append(dependencyList[index]);
                continue;
            }

            if (character == '$' && index + 1 < dependencyList.Length && dependencyList[index + 1] == '$')
            {
                dependency.Append('$');
                index++;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (dependency.Length > 0)
                {
                    dependencies.Add(dependency.ToString());
                    dependency.Clear();
                }
                continue;
            }

            dependency.Append(character);
        }

        if (dependency.Length > 0)
        {
            dependencies.Add(dependency.ToString());
        }

        return dependencies;
    }

    private static void NormalizeMetalBufferBindings(FileInfo outputFile)
    {
        string metal = File.ReadAllText(outputFile.FullName);
        const string bufferAnnotationPattern = @"(?<decl>[^,\n()]+?\s+\w+\s*)\[\[buffer\((?<index>\d+)\)\]\]";

        List<Match> matches = Regex.Matches(metal, bufferAnnotationPattern, RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToList();

        Dictionary<int, int> replacementsByMatchIndex = new();
        List<(int MatchIndex, int OriginalIndex)> uniformBuffers = [];
        List<(int MatchIndex, int OriginalIndex)> storageBuffers = [];

        foreach ((Match match, int matchIndex) in matches.Select((m, i) => (m, i)))
        {
            string declaration = match.Groups["decl"].Value;
            int originalIndex = int.Parse(match.Groups["index"].Value);

            if (IsMetalUniformBufferDeclaration(declaration))
            {
                uniformBuffers.Add((matchIndex, originalIndex));
            }
            else if (IsMetalStorageBufferDeclaration(declaration))
            {
                storageBuffers.Add((matchIndex, originalIndex));
            }
        }

        foreach ((int matchIndex, int originalIndex) in uniformBuffers.OrderBy(b => b.OriginalIndex))
        {
            replacementsByMatchIndex[matchIndex] = originalIndex;
        }

        int uniformBufferCount = uniformBuffers.Count == 0 ? 0 : uniformBuffers.Max(b => b.OriginalIndex) + 1;
        foreach ((int matchIndex, int originalIndex) in storageBuffers.OrderBy(b => b.OriginalIndex))
        {
            replacementsByMatchIndex[matchIndex] = uniformBufferCount + originalIndex;
        }

        if (replacementsByMatchIndex.Count == 0)
        {
            return;
        }

        int currentMatchIndex = 0;
        string normalized = Regex.Replace(
            metal,
            bufferAnnotationPattern,
            match =>
            {
                int replacementIndex = replacementsByMatchIndex.TryGetValue(currentMatchIndex, out int replacement)
                    ? replacement
                    : int.Parse(match.Groups["index"].Value);
                currentMatchIndex++;
                return $"{match.Groups["decl"].Value}[[buffer({replacementIndex})]]";
            },
            RegexOptions.CultureInvariant);

        File.WriteAllText(outputFile.FullName, normalized);
    }

    private static bool IsMetalUniformBufferDeclaration(string declaration)
    {
        return declaration.Contains(" constant*", StringComparison.Ordinal)
            || declaration.Contains(" constant *", StringComparison.Ordinal);
    }

    private static bool IsMetalStorageBufferDeclaration(string declaration)
    {
        return declaration.Contains(" device*", StringComparison.Ordinal)
            || declaration.Contains(" device *", StringComparison.Ordinal);
    }

    // A WGSL resource declaration: both attributes in either order, then the variable and its type.
    private static readonly Regex WebGpuDeclarationPattern = new(
        @"(?<attributes>(?:@(?:binding|group)\(\d+\)\s*){2})var(?<address><[^>]*>)?\s+(?<name>\w+)\s*:\s*(?<type>[^;]+);",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // SDL GPU's WebGPU backend infers a bind group layout from the WGSL text and needs the read-only group's
    // bindings dense from 0: each sampled texture followed by its own sampler, then the storage textures, then
    // the storage buffers. Slang emits the register index as the binding, so a texture collides with its
    // sampler and a storage buffer sits where a sampler belongs. No register shift expresses the interleave,
    // so the bindings are rewritten from the reflected resources. Read-write and uniform groups use the index.
    internal static void NormalizeWebGpuBindings(FileInfo outputFile, ShaderStageDto stage, List<ResourceBinding> bindings)
    {
        string wgsl = File.ReadAllText(outputFile.FullName);
        int sampledTextureCount = bindings.Count(binding => binding.Type == ResourceType.SampledTexture);
        HashSet<ResourceBinding> rewritten = new();

        string normalized = WebGpuDeclarationPattern.Replace(wgsl, match =>
        {
            string attributes = match.Groups["attributes"].Value;
            int group = int.Parse(Regex.Match(attributes, @"@group\((\d+)\)").Groups[1].Value);
            int index = int.Parse(Regex.Match(attributes, @"@binding\((\d+)\)").Groups[1].Value);
            string name = match.Groups["name"].Value;
            ResourceType type = ClassifyWebGpuDeclaration(match.Groups["address"].Value, match.Groups["type"].Value.Trim(), name, stage);

            ResourceBinding binding = bindings.FirstOrDefault(candidate => candidate.Space == group && candidate.Index == index && candidate.Type == type);
            if (binding.Name == null)
            {
                throw new ShaderBindingValidationException(
                    $"WGSL declares '{name}' as {GetResourceTypeName(type)} at group {group} binding {index} in the {stage} shader, " +
                    "but the reflection lists no such resource.");
            }

            rewritten.Add(binding);
            return $"@group({group}) @binding({GetWebGpuBinding(binding, sampledTextureCount)}) {match.Value[attributes.Length..]}";
        });

        foreach (ResourceBinding binding in bindings)
        {
            if (!rewritten.Contains(binding))
            {
                throw new ShaderBindingValidationException(
                    $"Parameter '{binding.Name}' in the {stage} shader has no declaration in the generated WGSL, so its WebGPU binding could not be assigned.");
            }
        }

        File.WriteAllText(outputFile.FullName, normalized);
    }

    // SDL GPU's WebGPU backend binds a texture_2d<f32> as filterable float, which WebGPU rejects for a 32-bit float texture on a device
    // without float32-filterable. Its SDLGPU_ForceAllowSamplingForTexture(group, binding) directive, anywhere in the WGSL, binds that
    // texture as unfilterable-float and its sampler as non-filtering instead.
    internal static string AddWebGpuUnfilterableTextureDirectives(string wgsl, List<ResourceBinding> bindings)
    {
        int sampledTextureCount = bindings.Count(binding => binding.Type == ResourceType.SampledTexture);
        IEnumerable<string> directives = bindings
            .Where(binding => binding.IsUnfilterable)
            .Select(binding => $"// SDLGPU_ForceAllowSamplingForTexture({binding.Space}, {GetWebGpuBinding(binding, sampledTextureCount)})\n");
        return string.Concat(directives) + wgsl;
    }

    private static int GetWebGpuBinding(ResourceBinding binding, int sampledTextureCount) => binding.Type switch
    {
        ResourceType.SampledTexture => 2 * binding.Index,
        ResourceType.Sampler => 2 * binding.Index + 1,
        // Read-only storage resources keep the order the read-only index space already gives them, moved
        // past the sampler each sampled texture adds. The reflection never classifies a read-only storage
        // texture today, so in practice this places storage buffers.
        ResourceType.StorageTexture or ResourceType.StorageBuffer => sampledTextureCount + binding.Index,
        _ => binding.Index
    };

    // A buffer has an address space and a handle (texture, sampler) has none, so the address space decides first: a
    // buffer's element type is user-named and may well start with "sampler" or "texture".
    private static ResourceType ClassifyWebGpuDeclaration(string addressSpace, string type, string name, ShaderStageDto stage)
    {
        if (addressSpace.Contains("storage", StringComparison.Ordinal))
        {
            return addressSpace.Contains("read_write", StringComparison.Ordinal) ? ResourceType.ReadWriteStorageBuffer : ResourceType.StorageBuffer;
        }

        if (addressSpace.Contains("uniform", StringComparison.Ordinal))
        {
            return ResourceType.UniformBuffer;
        }

        if (addressSpace.Length == 0 && type.StartsWith("sampler", StringComparison.Ordinal))
        {
            return ResourceType.Sampler;
        }

        if (addressSpace.Length == 0 && type.StartsWith("texture_storage_", StringComparison.Ordinal))
        {
            return type.Contains("write", StringComparison.Ordinal) ? ResourceType.ReadWriteStorageTexture : ResourceType.StorageTexture;
        }

        if (addressSpace.Length == 0 && type.StartsWith("texture_", StringComparison.Ordinal))
        {
            return ResourceType.SampledTexture;
        }

        throw new ShaderBindingValidationException($"WGSL declares '{name}' in the {stage} shader as var{addressSpace} : {type}, which is not a resource the WebGPU binding rewrite knows.");
    }

    // A struct declaration and its members. WGSL struct members hold no braces.
    private static readonly Regex WebGpuStructPattern = new(@"\bstruct\s+(?<name>\w+)\s*\{[^{}]*\}", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // An entry point's attributes and signature, up to its body.
    private static readonly Regex WebGpuEntryPointSignaturePattern = new(@"@(?:vertex|fragment|compute)\b(?<signature>[^{]*)\{", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The type of a parameter or of the return value, after its attributes. A WGSL entry point takes and returns a struct
    // only directly, never nested in another struct or an array.
    private static readonly Regex WebGpuSignatureTypePattern = new(
        @"(?::|->)\s*(?:@\w+\b(?:\([^()]*\))?\s*)*(?<type>\w+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WebGpuLocationPattern = new(@"@location\([^()]*\)\s*", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Slang keeps @location on the SV_Target members of a struct that only a helper function returns, and there it turns
    // each SV_TargetN into @location(0). WGSL requires the locations of one struct to differ, so WebGPU rejects the whole
    // module. Only a struct an entry point takes or returns is stage input or output, so the others lose
    // their @location, which means nothing there.
    internal static string RemoveWebGpuLocationOutsideStageInterface(string wgsl)
    {
        HashSet<string> stageInterfaceTypes = WebGpuEntryPointSignaturePattern.Matches(wgsl)
            .SelectMany(entryPoint => WebGpuSignatureTypePattern.Matches(entryPoint.Groups["signature"].Value))
            .Select(type => type.Groups["type"].Value)
            .ToHashSet(StringComparer.Ordinal);

        return WebGpuStructPattern.Replace(
            wgsl,
            match => stageInterfaceTypes.Contains(match.Groups["name"].Value) ? match.Value : WebGpuLocationPattern.Replace(match.Value, ""));
    }

    // The attributes of a struct member or function parameter: a run of attributes followed by its name and a colon.
    private static readonly Regex WebGpuMemberAttributesPattern = new(
        @"(?:@\w+\b(?:\([^()]*\))?\s*)+(?=\w+\s*:)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex WebGpuInterpolatePattern = new(@"@interpolate\([^()]*\)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // When a shader passes its stage input struct to a helper function, Slang keeps the source struct for the helper and
    // copies the interpolation modifiers onto its members, which have no @location. WGSL allows @interpolate only with
    // @location, so WebGPU rejects the whole module. Without @location the attribute means nothing, so it is removed.
    internal static string RemoveWebGpuInterpolationWithoutLocation(string wgsl) => WebGpuMemberAttributesPattern.Replace(
        wgsl,
        match => match.Value.Contains("@location(", StringComparison.Ordinal) ? match.Value : WebGpuInterpolatePattern.Replace(match.Value, ""));

    private static void ValidateBindings(ShaderStageDto stage, List<ResourceBinding> bindings)
    {
        // Determine expected spaces based on shader stage.
        // SDL GPU Vulkan backend descriptor set layout:
        // - Vertex: readonly resources in space 0, uniforms in space 1
        // - Fragment: readonly resources in space 2, uniforms in space 3
        // - Compute: readonly resources in space 0, readwrite resources in space 1, uniforms in space 2
        int expectedReadOnlyResourceSpace;
        int expectedReadWriteResourceSpace;
        int expectedUniformSpace;
        string stageName;

        switch (stage)
        {
            case ShaderStageDto.Vertex:
                expectedReadOnlyResourceSpace = 0;
                expectedReadWriteResourceSpace = -1;
                expectedUniformSpace = 1;
                stageName = "vertex";
                break;
            case ShaderStageDto.Fragment:
                expectedReadOnlyResourceSpace = 2;
                expectedReadWriteResourceSpace = -1;
                expectedUniformSpace = 3;
                stageName = "fragment";
                break;
            case ShaderStageDto.Compute:
                expectedReadOnlyResourceSpace = 0;
                expectedReadWriteResourceSpace = 1;
                expectedUniformSpace = 2;
                stageName = "compute";
                break;
            default:
                throw new InvalidOperationException($"Unknown shader stage: {stage}");
        }

        foreach (ResourceBinding binding in bindings)
        {
            int expectedSpace;
            if (binding.Type == ResourceType.UniformBuffer)
            {
                expectedSpace = expectedUniformSpace;
            }
            else if (binding.Type == ResourceType.ReadWriteStorageTexture || binding.Type == ResourceType.ReadWriteStorageBuffer)
            {
                expectedSpace = expectedReadWriteResourceSpace;
            }
            else
            {
                expectedSpace = expectedReadOnlyResourceSpace;
            }

            if (binding.Space != expectedSpace)
            {
                throw new ShaderBindingValidationException(
                    $"Parameter '{binding.Name}' in {stageName} shader uses space {binding.Space}, " +
                    $"but SDL GPU requires space {expectedSpace} for {GetResourceTypeName(binding.Type)}");
            }
        }

        // Validate uniform buffers are contiguous starting at 0
        int uniformExpectedIndex = 0;
        foreach (ResourceBinding uniformBuffer in bindings.Where(b => b.Type == ResourceType.UniformBuffer).OrderBy(b => b.Index))
        {
            if (uniformBuffer.Index != uniformExpectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Uniform buffer '{uniformBuffer.Name}' in {stageName} shader has index {uniformBuffer.Index}, but expected {uniformExpectedIndex}. " +
                    $"SDL GPU requires uniform buffers at indices 0..N-1");
            }
            uniformExpectedIndex++;
        }

        // Validate index ordering within the resource space
        // Read-only resources: sampled textures, then storage textures, then storage buffers
        // Read-write resources (compute only): separate index space — readwrite storage textures, then readwrite storage buffers
        List<ResourceBinding> readOnlyResourceBindings = bindings
            .Where(b => b.Type != ResourceType.UniformBuffer && b.Type != ResourceType.Sampler
                && b.Type != ResourceType.ReadWriteStorageTexture && b.Type != ResourceType.ReadWriteStorageBuffer)
            .OrderBy(b => b.Index)
            .ToList();

        List<ResourceBinding> sampledTextures = readOnlyResourceBindings.Where(b => b.Type == ResourceType.SampledTexture).ToList();
        List<ResourceBinding> storageTextures = readOnlyResourceBindings.Where(b => b.Type == ResourceType.StorageTexture).ToList();
        List<ResourceBinding> storageBuffers = readOnlyResourceBindings.Where(b => b.Type == ResourceType.StorageBuffer).ToList();

        int expectedIndex = 0;

        // Validate sampled textures come first and are contiguous starting at 0
        foreach (ResourceBinding tex in sampledTextures.OrderBy(t => t.Index))
        {
            if (tex.Index != expectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Sampled texture '{tex.Name}' has index {tex.Index}, but expected {expectedIndex}. " +
                    $"SDL GPU requires sampled textures at indices 0..N-1");
            }
            expectedIndex++;
        }

        // Validate storage textures come next
        foreach (ResourceBinding tex in storageTextures.OrderBy(t => t.Index))
        {
            if (tex.Index != expectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Storage texture '{tex.Name}' has index {tex.Index}, but expected {expectedIndex}. " +
                    $"SDL GPU requires storage textures immediately after sampled textures");
            }
            expectedIndex++;
        }

        // Validate storage buffers come after storage textures
        foreach (ResourceBinding buf in storageBuffers.OrderBy(b => b.Index))
        {
            if (buf.Index != expectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Storage buffer '{buf.Name}' has index {buf.Index}, but expected {expectedIndex}. " +
                    $"SDL GPU requires storage buffers immediately after storage textures");
            }
            expectedIndex++;
        }

        // Read-write resources use a separate index space starting from 0
        List<ResourceBinding> readWriteStorageTextures = bindings.Where(b => b.Type == ResourceType.ReadWriteStorageTexture).ToList();
        List<ResourceBinding> readWriteStorageBuffers = bindings.Where(b => b.Type == ResourceType.ReadWriteStorageBuffer).ToList();

        int rwExpectedIndex = 0;

        // Validate read-write storage textures start at index 0 and are contiguous
        foreach (ResourceBinding tex in readWriteStorageTextures.OrderBy(t => t.Index))
        {
            if (tex.Index != rwExpectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Read-write storage texture '{tex.Name}' has index {tex.Index}, but expected {rwExpectedIndex}.");
            }
            rwExpectedIndex++;
        }

        // Validate read-write storage buffers come after read-write storage textures
        foreach (ResourceBinding buf in readWriteStorageBuffers.OrderBy(b => b.Index))
        {
            if (buf.Index != rwExpectedIndex)
            {
                throw new ShaderBindingValidationException(
                    $"Read-write storage buffer '{buf.Name}' has index {buf.Index}, but expected {rwExpectedIndex}.");
            }
            rwExpectedIndex++;
        }

        ValidateSamplerTexturePairings(stageName, bindings);
    }

    private static void ValidateSamplerTexturePairings(string stageName, List<ResourceBinding> bindings)
    {
        List<ResourceBinding> sampledTextures = bindings.Where(b => b.Type == ResourceType.SampledTexture).ToList();
        List<ResourceBinding> samplers = bindings.Where(b => b.Type == ResourceType.Sampler).ToList();

        foreach (ResourceBinding sampledTexture in sampledTextures)
        {
            bool hasMatchingSampler = samplers.Any(s => s.Space == sampledTexture.Space && s.Index == sampledTexture.Index);
            if (!hasMatchingSampler)
            {
                throw new ShaderBindingValidationException(
                    $"Sampled texture '{sampledTexture.Name}' in {stageName} shader uses index {sampledTexture.Index} in space {sampledTexture.Space}, " +
                    "but SDL GPU requires a sampler at the same index and space");
            }
        }

        foreach (ResourceBinding sampler in samplers)
        {
            bool hasMatchingTexture = sampledTextures.Any(t => t.Space == sampler.Space && t.Index == sampler.Index);
            if (!hasMatchingTexture)
            {
                throw new ShaderBindingValidationException(
                    $"Sampler '{sampler.Name}' in {stageName} shader uses index {sampler.Index} in space {sampler.Space}, " +
                    "but SDL GPU requires a sampled texture at the same index and space");
            }
        }
    }

    private static string GetResourceTypeName(ResourceType type) => type switch
    {
        ResourceType.SampledTexture => "sampled textures",
        ResourceType.StorageTexture => "storage textures",
        ResourceType.StorageBuffer => "storage buffers",
        ResourceType.Sampler => "samplers",
        ResourceType.UniformBuffer => "uniform buffers",
        ResourceType.ReadWriteStorageTexture => "read-write storage textures",
        ResourceType.ReadWriteStorageBuffer => "read-write storage buffers",
        _ => type.ToString()
    };

    private static ShaderReflection ParseReflectionData(FileInfo reflectionFile, string expectedEntryPoint)
    {
        string json = File.ReadAllText(reflectionFile.FullName);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        ShaderStageDto stage = ShaderStageDto.Vertex;
        uint threadCountX = 1;
        uint threadCountY = 1;
        uint threadCountZ = 1;

        JsonElement selectedEntryPoint = default;
        bool hasSelectedEntryPoint = false;
        if (root.TryGetProperty("entryPoints", out JsonElement entryPoints))
        {
            foreach (JsonElement candidate in entryPoints.EnumerateArray())
            {
                if (candidate.TryGetProperty("name", out JsonElement candidateName) &&
                    candidateName.GetString() == expectedEntryPoint)
                {
                    selectedEntryPoint = candidate;
                    hasSelectedEntryPoint = true;
                    break;
                }
            }
        }

        if (!hasSelectedEntryPoint)
        {
            throw new ShaderCompilationException(
                $"Reflection output does not contain entry point '{expectedEntryPoint}'.");
        }

        if (selectedEntryPoint.TryGetProperty("stage", out JsonElement stageElement))
        {
            string? stageStr = stageElement.GetString()?.ToLower();
            stage = stageStr switch
            {
                "vertex" => ShaderStageDto.Vertex,
                "fragment" or "pixel" => ShaderStageDto.Fragment,
                "compute" => ShaderStageDto.Compute,
                _ => throw new InvalidOperationException($"Unknown shader stage '{stageStr}'")
            };
        }

        if (selectedEntryPoint.TryGetProperty("threadGroupSize", out JsonElement threadGroupSize))
        {
            JsonElement.ArrayEnumerator enumerator = threadGroupSize.EnumerateArray();
            if (enumerator.MoveNext())
            {
                threadCountX = enumerator.Current.GetUInt32();
            }
            if (enumerator.MoveNext())
            {
                threadCountY = enumerator.Current.GetUInt32();
            }
            if (enumerator.MoveNext())
            {
                threadCountZ = enumerator.Current.GetUInt32();
            }
        }

        ShaderUniformSlotSizes shaderUniformSlots = new();

        byte samplers = 0;
        byte storageTextures = 0;
        byte storageBuffers = 0;
        byte readWriteStorageTextures = 0;
        byte readWriteStorageBuffers = 0;

        Dictionary<int, uint> storageBufferElementSizesByRegisterIndex = new();
        Dictionary<int, uint> readWriteStorageBufferElementSizesByRegisterIndex = new();

        // The registers of StructuredBuffer<T> and RWStructuredBuffer<T>, which Direct3D 12 reads through a structured view, as opposed to a ByteAddressBuffer's raw one.
        HashSet<int> structuredStorageBufferRegisterIndices = new();
        HashSet<int> readWriteStructuredStorageBufferRegisterIndices = new();

        List<ResourceBinding> resourceBindings = new();

        HashSet<string> usedParameterNames = GetUsedParameterNames(selectedEntryPoint);
        if (root.TryGetProperty("parameters", out JsonElement parameters))
        {
            foreach (JsonElement param in parameters.EnumerateArray())
            {
                string? reflectedParameterName = param.TryGetProperty("name", out JsonElement reflectedName)
                    ? reflectedName.GetString()
                    : null;
                if (reflectedParameterName == null || !usedParameterNames.Contains(reflectedParameterName))
                {
                    continue;
                }

                string paramName = reflectedParameterName;
                if (!param.TryGetProperty("type", out JsonElement paramType) || !paramType.TryGetProperty("kind", out JsonElement kindElement))
                {
                    throw new ShaderCompilationException($"Reflection of parameter '{paramName}' in the {DescribeStage(stage)} shader has no type or type kind.");
                }

                string? kind = kindElement.GetString();
                (int space, int index) = GetBindingInfo(param);
                bool isUnfilterable = HasUserAttribute(param, "Unfilterable");
                if (isUnfilterable && !IsReadOnlyFloatTexture(paramType))
                {
                    throw new ShaderBindingValidationException(
                        $"Parameter '{paramName}' in the {DescribeStage(stage)} shader is marked [Unfilterable], which only a read-only texture of floats such as Texture2D<float> takes.");
                }

                switch (kind)
                {
                    case "samplerState":
                        samplers++;
                        resourceBindings.Add(new ResourceBinding(paramName, ResourceType.Sampler, space, index));
                        break;
                    case "resource":
                        if (!paramType.TryGetProperty("baseShape", out JsonElement baseShapeElement))
                        {
                            throw new ShaderCompilationException($"Reflection of resource '{paramName}' in the {DescribeStage(stage)} shader has no base shape.");
                        }

                        string? baseShape = baseShapeElement.GetString();
                        bool isReadWrite = IsReadWrite(paramType);

                        if (baseShape is "structuredBuffer" or "byteAddressBuffer")
                        {
                            // A byte address buffer has no element type, so its size stays 0 and the runtime skips the element-size check.
                            uint elementSize = ComputeStructuredBufferElementSize(paramType);
                            bool isStructured = baseShape == "structuredBuffer";
                            if (isReadWrite)
                            {
                                readWriteStorageBufferElementSizesByRegisterIndex[index] = elementSize;
                                if (isStructured)
                                {
                                    readWriteStructuredStorageBufferRegisterIndices.Add(index);
                                }

                                readWriteStorageBuffers++;
                                resourceBindings.Add(new ResourceBinding(paramName, ResourceType.ReadWriteStorageBuffer, space, index));
                            }
                            else
                            {
                                storageBufferElementSizesByRegisterIndex[index] = elementSize;
                                if (isStructured)
                                {
                                    structuredStorageBufferRegisterIndices.Add(index);
                                }

                                storageBuffers++;
                                resourceBindings.Add(new ResourceBinding(paramName, ResourceType.StorageBuffer, space, index));
                            }
                        }
                        else if (baseShape != null && baseShape != "textureBuffer" && baseShape.StartsWith("texture", StringComparison.Ordinal))
                        {
                            if (isReadWrite)
                            {
                                readWriteStorageTextures++;
                                resourceBindings.Add(new ResourceBinding(paramName, ResourceType.ReadWriteStorageTexture, space, index));
                            }
                            else
                            {
                                // texture2D and other texture types are sampled textures
                                resourceBindings.Add(new ResourceBinding(paramName, ResourceType.SampledTexture, space, index, isUnfilterable));
                            }
                        }
                        else
                        {
                            // Buffer<T> and any other shape SDL GPU has no slot for.
                            string replacement = isReadWrite ? "RWStructuredBuffer<T>, RWByteAddressBuffer or RWTexture2D<T>" : "StructuredBuffer<T>, ByteAddressBuffer or a texture";
                            throw new ShaderBindingValidationException(
                                $"Parameter '{paramName}' in the {DescribeStage(stage)} shader is a {DescribeReflectedType(baseShape, isReadWrite)}, which SDL GPU cannot bind; use {replacement}.");
                        }
                        break;
                    case "constantBuffer":
                        AdjustUniformBuffers(param, ref shaderUniformSlots);
                        resourceBindings.Add(new ResourceBinding(paramName, ResourceType.UniformBuffer, space, index));
                        break;
                    case "array":
                        string elementDescription = paramType.TryGetProperty("elementType", out JsonElement arrayElementType)
                            ? DescribeReflectedType(arrayElementType)
                            : "bindings";
                        throw new ShaderBindingValidationException(
                            $"Parameter '{paramName}' in the {DescribeStage(stage)} shader is an array of {elementDescription}, which SDL GPU cannot bind; declare each element as its own parameter.");
                    default:
                        throw new ShaderBindingValidationException(
                            $"Parameter '{paramName}' in the {DescribeStage(stage)} shader is a {DescribeReflectedType(paramType)}, which the shader compiler does not know how to bind.");
                }
            }
        }

        // Validate bindings conform to SDL GPU requirements
        ValidateBindings(stage, resourceBindings);

        // The textures that precede the storage buffers in their register space do not take an SDL storage buffer slot.
        int readOnlyTextureCount = resourceBindings.Count(b => b.Type is ResourceType.SampledTexture or ResourceType.StorageTexture);
        ShaderBindingLayout shaderBindingLayout = new ShaderBindingLayout(
            new ShaderBindingCounts(samplers, storageTextures, storageBuffers, readWriteStorageTextures, readWriteStorageBuffers),
            shaderUniformSlots,
            BuildStorageBufferElementSizes(storageBufferElementSizesByRegisterIndex, readOnlyTextureCount),
            BuildStorageBufferElementSizes(readWriteStorageBufferElementSizesByRegisterIndex, readWriteStorageTextures),
            BuildStructuredStorageBufferSlots(structuredStorageBufferRegisterIndices, readOnlyTextureCount),
            BuildStructuredStorageBufferSlots(readWriteStructuredStorageBufferRegisterIndices, readWriteStorageTextures));
        return new ShaderReflection(stage, shaderBindingLayout, threadCountX, threadCountY, threadCountZ, resourceBindings);
    }

    internal static HashSet<string> GetUsedParameterNames(JsonElement entryPoint)
    {
        HashSet<string> usedParameterNames = new(StringComparer.Ordinal);
        string entryPointName = entryPoint.TryGetProperty("name", out JsonElement reflectedName) &&
            reflectedName.ValueKind == JsonValueKind.String
                ? reflectedName.GetString() ?? "unknown"
                : "unknown";
        if (!entryPoint.TryGetProperty("bindings", out JsonElement bindings) ||
            bindings.ValueKind != JsonValueKind.Array)
        {
            throw new ShaderCompilationException(
                $"Reflection entry point '{entryPointName}' does not contain a bindings array.");
        }

        foreach (JsonElement binding in bindings.EnumerateArray())
        {
            if (binding.ValueKind != JsonValueKind.Object ||
                !binding.TryGetProperty("name", out JsonElement name) ||
                name.ValueKind != JsonValueKind.String ||
                !binding.TryGetProperty("binding", out JsonElement bindingInfo) ||
                bindingInfo.ValueKind != JsonValueKind.Object ||
                !bindingInfo.TryGetProperty("used", out JsonElement used) ||
                used.ValueKind != JsonValueKind.Number ||
                !used.TryGetInt32(out int usedValue))
            {
                throw new ShaderCompilationException(
                    $"Reflection entry point '{entryPointName}' contains a malformed binding.");
            }

            if (usedValue == 0)
            {
                continue;
            }

            string? parameterName = name.GetString();
            if (string.IsNullOrEmpty(parameterName))
            {
                throw new ShaderCompilationException(
                    $"Reflection entry point '{entryPointName}' contains a binding without a name.");
            }

            usedParameterNames.Add(parameterName);
        }

        return usedParameterNames;
    }

    private static bool HasUserAttribute(JsonElement param, string name)
    {
        return param.TryGetProperty("userAttribs", out JsonElement attributes)
            && attributes.EnumerateArray().Any(attribute => attribute.TryGetProperty("name", out JsonElement attributeName) && attributeName.GetString() == name);
    }

    // A read-only texture whose texels are floats, as a scalar or a vector.
    private static bool IsReadOnlyFloatTexture(JsonElement type)
    {
        if (!type.TryGetProperty("kind", out JsonElement kind) || kind.GetString() != "resource" ||
            !type.TryGetProperty("baseShape", out JsonElement baseShape) || baseShape.GetString() is not { } shape ||
            !shape.StartsWith("texture", StringComparison.Ordinal) || shape == "textureBuffer" || IsReadWrite(type) ||
            !type.TryGetProperty("resultType", out JsonElement resultType))
        {
            return false;
        }

        JsonElement scalar = resultType.TryGetProperty("elementType", out JsonElement elementType) ? elementType : resultType;
        return scalar.TryGetProperty("scalarType", out JsonElement scalarType) && scalarType.GetString() is { } name && name.StartsWith("float", StringComparison.Ordinal);
    }

    private static (int space, int index) GetBindingInfo(JsonElement param)
    {
        int space = 0;
        int index = 0;

        if (param.TryGetProperty("binding", out JsonElement binding))
        {
            if (binding.TryGetProperty("space", out JsonElement spaceEl))
            {
                space = spaceEl.GetInt32();
            }
            if (binding.TryGetProperty("index", out JsonElement indexEl))
            {
                index = indexEl.GetInt32();
            }
        }

        return (space, index);
    }

    private static void AdjustUniformBuffers(JsonElement param, ref ShaderUniformSlotSizes shaderUniformSlots)
    {
        // For constant buffers, binding information is required
        if (!param.TryGetProperty("binding", out JsonElement binding))
        {
            throw new InvalidOperationException("constantBuffer parameter missing required 'binding' property");
        }

        if (!binding.TryGetProperty("index", out JsonElement indexElement))
        {
            throw new InvalidOperationException("constantBuffer binding missing required 'index' property");
        }

        if (!indexElement.TryGetInt32(out int slotIndex))
        {
            throw new InvalidOperationException("constantBuffer binding 'index' is not a valid integer");
        }

        // Extract size information from type.elementVarLayout.binding
        if (!param.TryGetProperty("type", out JsonElement typeElement))
        {
            throw new InvalidOperationException("constantBuffer parameter missing required 'type' property");
        }

        if (!typeElement.TryGetProperty("elementVarLayout", out JsonElement elementVarLayout))
        {
            throw new InvalidOperationException("constantBuffer type missing required 'elementVarLayout' property");
        }

        if (!elementVarLayout.TryGetProperty("binding", out JsonElement layoutBinding))
        {
            throw new InvalidOperationException("constantBuffer elementVarLayout missing required 'binding' property");
        }

        if (!layoutBinding.TryGetProperty("size", out JsonElement sizeElement))
        {
            throw new InvalidOperationException("constantBuffer layout binding missing required 'size' property");
        }

        if (!sizeElement.TryGetByte(out byte bufferSize))
        {
            throw new InvalidOperationException("constantBuffer layout binding 'size' is not a valid integer");
        }

        // Update the appropriate slot based on the index
        // Valid indices are 0-3 corresponding to Slot1-Slot4
        if (slotIndex < 0 || slotIndex > 3)
        {
            throw new InvalidOperationException($"constantBuffer slot index {slotIndex} is out of valid range [0-3]");
        }

        shaderUniformSlots = slotIndex switch
        {
            0 => shaderUniformSlots with { Slot0 = bufferSize },
            1 => shaderUniformSlots with { Slot1 = bufferSize },
            2 => shaderUniformSlots with { Slot2 = bufferSize },
            3 => shaderUniformSlots with { Slot3 = bufferSize },
            // TODO: error message
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    private static void WriteComputeMetadata(
        DirectoryInfo outputDir,
        string filenameWithoutExt,
        ShaderBindingLayout resources,
        List<ShaderInstanceDto> shaderInstances,
        string sourceHash,
        List<string> sourceDependencies,
        uint threadCountX,
        uint threadCountY,
        uint threadCountZ)
    {
        FileInfo metadataFile = new FileInfo(Path.Combine(outputDir.FullName, $"{filenameWithoutExt}.metadata.json"));
        ComputeShaderMetadataDto metadata = new ComputeShaderMetadataDto
        {
            BindingLayout = resources,
            Shaders = shaderInstances,
            SourceHash = sourceHash,
            SourceDependencies = sourceDependencies,
            SlangVersion = SlangVersion,
            ThreadCountX = threadCountX,
            ThreadCountY = threadCountY,
            ThreadCountZ = threadCountZ
        };
        using FileStream stream = metadataFile.Create();
        JsonSerializer.Serialize(stream, metadata, ShaderMetadataJsonContext.Default.ComputeShaderMetadataDto);
    }

    private static void WriteGraphicsMetadata(
        DirectoryInfo outputDir,
        string filenameWithoutExt,
        ShaderBindingLayout vertexBindingLayout,
        List<ShaderInstanceDto> vertexShaders,
        ShaderBindingLayout fragmentBindingLayout,
        List<ShaderInstanceDto> fragmentShaders,
        string sourceHash,
        List<string> sourceDependencies)
    {
        FileInfo metadataFile = new FileInfo(Path.Combine(outputDir.FullName, $"{filenameWithoutExt}.metadata.json"));
        GraphicsShaderProgramMetadataDto metadata = new GraphicsShaderProgramMetadataDto
        {
            Vertex = new GraphicsShaderStageMetadataDto
            {
                BindingLayout = vertexBindingLayout,
                Shaders = vertexShaders
            },
            Fragment = new GraphicsShaderStageMetadataDto
            {
                BindingLayout = fragmentBindingLayout,
                Shaders = fragmentShaders
            },
            SourceHash = sourceHash,
            SourceDependencies = sourceDependencies,
            SlangVersion = SlangVersion
        };

        using FileStream stream = metadataFile.Create();
        JsonSerializer.Serialize(stream, metadata, ShaderMetadataJsonContext.Default.GraphicsShaderProgramMetadataDto);
    }

    private static bool ShouldSkipCompilation(FileInfo filePath, DirectoryInfo outputDir, bool force)
    {
        if (force)
        {
            return false;
        }

        string filenameWithoutExt = Path.GetFileNameWithoutExtension(filePath.Name);
        FileInfo metadataFile = new FileInfo(Path.Combine(outputDir.FullName, $"{filenameWithoutExt}.metadata.json"));

        if (!metadataFile.Exists)
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(metadataFile.FullName);
            ShaderMetadataHeaderDto? metadata = JsonSerializer.Deserialize(json, ShaderMetadataJsonContext.Default.ShaderMetadataHeaderDto);

            if (metadata?.SourceHash == null || metadata.SourceDependencies is not { Count: > 0 })
            {
                return false;
            }

            // Force recompilation if slang version is missing or different
            if (metadata.SlangVersion == null || metadata.SlangVersion != SlangVersion)
            {
                return false;
            }

            if (metadata.Kind != ShaderKindDto.Graphics && metadata.Stage != ShaderStageDto.Compute)
            {
                return false;
            }

            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            List<(JsonElement Shaders, string SourceEntryPoint)> shaderCollections = new();
            if (metadata.Kind == ShaderKindDto.Graphics)
            {
                if (!root.TryGetProperty("vertex", out JsonElement vertex) ||
                    vertex.TryGetProperty("entryPoint", out JsonElement _) ||
                    !vertex.TryGetProperty("shaders", out JsonElement vertexShaders) ||
                    vertexShaders.ValueKind != JsonValueKind.Array ||
                    !root.TryGetProperty("fragment", out JsonElement fragment) ||
                    fragment.TryGetProperty("entryPoint", out JsonElement _) ||
                    !fragment.TryGetProperty("shaders", out JsonElement fragmentShaders) ||
                    fragmentShaders.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }

                shaderCollections.Add((vertexShaders, "vertexMain"));
                shaderCollections.Add((fragmentShaders, "fragmentMain"));
            }
            else
            {
                if (!root.TryGetProperty("shaders", out JsonElement shaders) || shaders.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }

                shaderCollections.Add((shaders, "computeMain"));
            }

            foreach ((JsonElement shaders, string sourceEntryPoint) in shaderCollections)
            {
                HashSet<ShaderFormatDto> cachedFormats = [];
                foreach (JsonElement shader in shaders.EnumerateArray())
                {
                    if (!shader.TryGetProperty("format", out JsonElement formatElement) ||
                        formatElement.ValueKind != JsonValueKind.String ||
                        !Enum.TryParse(formatElement.GetString(), ignoreCase: true, out ShaderFormatDto format) ||
                        !cachedFormats.Add(format))
                    {
                        return false;
                    }

                    if (!shader.TryGetProperty("filename", out JsonElement filenameElement) ||
                        filenameElement.ValueKind != JsonValueKind.String ||
                        !shader.TryGetProperty("entryPoint", out JsonElement entryPointElement) ||
                        entryPointElement.ValueKind != JsonValueKind.String ||
                        entryPointElement.GetString() != sourceEntryPoint)
                    {
                        return false;
                    }

                    string? filename = filenameElement.GetString();
                    if (string.IsNullOrEmpty(filename) || !File.Exists(Path.Combine(outputDir.FullName, filename)))
                    {
                        return false;
                    }
                }

                if (!cachedFormats.SetEquals(TargetFormats))
                {
                    return false;
                }
            }

            string currentHash = CalculateSourceHash(filePath, metadata.SourceDependencies);
            return metadata.SourceHash == currentHash;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static StorageBufferElementSizes BuildStorageBufferElementSizes(Dictionary<int, uint> elementSizesByRegisterIndex, int firstStorageBufferRegisterIndex)
    {
        elementSizesByRegisterIndex.TryGetValue(firstStorageBufferRegisterIndex, out uint slot0);
        elementSizesByRegisterIndex.TryGetValue(firstStorageBufferRegisterIndex + 1, out uint slot1);
        elementSizesByRegisterIndex.TryGetValue(firstStorageBufferRegisterIndex + 2, out uint slot2);
        elementSizesByRegisterIndex.TryGetValue(firstStorageBufferRegisterIndex + 3, out uint slot3);
        return new StorageBufferElementSizes((ushort)slot0, (ushort)slot1, (ushort)slot2, (ushort)slot3);
    }

    // Bit i set: storage buffer slot i is structured. A slot is its register minus the textures before the storage buffers, as in BuildStorageBufferElementSizes.
    private static byte BuildStructuredStorageBufferSlots(HashSet<int> structuredRegisterIndices, int firstStorageBufferRegisterIndex)
    {
        int slots = 0;
        foreach (int registerIndex in structuredRegisterIndices)
        {
            slots |= 1 << (registerIndex - firstStorageBufferRegisterIndex);
        }

        return (byte)slots;
    }

    private static string DescribeStage(ShaderStageDto stage) => stage switch
    {
        ShaderStageDto.Vertex => "vertex",
        ShaderStageDto.Fragment => "fragment",
        ShaderStageDto.Compute => "compute",
        _ => stage.ToString().ToLowerInvariant()
    };

    private static bool IsReadWrite(JsonElement resourceType) =>
        resourceType.TryGetProperty("access", out JsonElement accessElement) && accessElement.GetString() == "readWrite";

    // Names a reflected parameter type by the HLSL type the shader author wrote, for error messages.
    private static string DescribeReflectedType(JsonElement type)
    {
        string? kind = type.TryGetProperty("kind", out JsonElement kindElement) ? kindElement.GetString() : null;
        return kind switch
        {
            "resource" => DescribeReflectedType(type.TryGetProperty("baseShape", out JsonElement baseShape) ? baseShape.GetString() : null, IsReadWrite(type)),
            "samplerState" => "SamplerState",
            "constantBuffer" => "ConstantBuffer<T>",
            "parameterBlock" => "ParameterBlock<T>",
            "array" => "array",
            null => "parameter of unknown kind",
            _ => $"parameter of kind '{kind}'"
        };
    }

    private static string DescribeReflectedType(string? baseShape, bool isReadWrite) => baseShape switch
    {
        "textureBuffer" => isReadWrite ? "RWBuffer<T>" : "Buffer<T>",
        "structuredBuffer" => isReadWrite ? "RWStructuredBuffer<T>" : "StructuredBuffer<T>",
        "byteAddressBuffer" => isReadWrite ? "RWByteAddressBuffer" : "ByteAddressBuffer",
        "accelerationStructure" => "RaytracingAccelerationStructure",
        "texture1D" => isReadWrite ? "RWTexture1D<T>" : "Texture1D",
        "texture2D" => isReadWrite ? "RWTexture2D<T>" : "Texture2D",
        "texture3D" => isReadWrite ? "RWTexture3D<T>" : "Texture3D",
        "textureCube" => "TextureCube",
        null => "resource of unknown shape",
        _ => $"resource of shape '{baseShape}'"
    };

    private static uint ComputeStructuredBufferElementSize(JsonElement resourceType)
    {
        if (!resourceType.TryGetProperty("resultType", out JsonElement resultType))
        {
            return 0;
        }

        string? kind = resultType.TryGetProperty("kind", out JsonElement kindEl) ? kindEl.GetString() : null;

        if (kind == "struct")
        {
            if (!resultType.TryGetProperty("fields", out JsonElement fields))
            {
                return 0;
            }

            uint maxEnd = 0;
            foreach (JsonElement field in fields.EnumerateArray())
            {
                if (field.TryGetProperty("binding", out JsonElement binding))
                {
                    uint offset = binding.TryGetProperty("offset", out JsonElement offEl) ? offEl.GetUInt32() : 0;
                    uint size = binding.TryGetProperty("size", out JsonElement sizeEl) ? sizeEl.GetUInt32() : 0;
                    maxEnd = Math.Max(maxEnd, offset + size);
                }
            }
            return maxEnd;
        }

        if (kind == "vector")
        {
            uint elementCount = resultType.TryGetProperty("elementCount", out JsonElement countEl) ? countEl.GetUInt32() : 0;
            if (!resultType.TryGetProperty("elementType", out JsonElement elementType))
            {
                return 0;
            }
            return elementCount * GetScalarSize(elementType);
        }

        if (kind == "scalar")
        {
            return GetScalarSize(resultType);
        }

        return 0;
    }

    private static uint GetScalarSize(JsonElement typeElement)
    {
        if (!typeElement.TryGetProperty("scalarType", out JsonElement scalarTypeEl))
        {
            return 0;
        }

        // bool is 4 bytes in SPIR-V/DXIL storage buffers but 1 byte in MSL — size is backend-dependent,
        // so return 0 (skip validation) rather than hardcode a target-specific value.
        return scalarTypeEl.GetString() switch
        {
            "float32" or "int32" or "uint32" => 4,
            "float64" or "int64" or "uint64" => 8,
            "float16" or "int16" or "uint16" => 2,
            "int8" or "uint8" => 1,
            _ => 0
        };
    }

    private async Task CompileShaderAsync(FileInfo filePath, bool force)
    {
        DirectoryInfo parentDir = filePath.Directory!;
        DirectoryInfo outputDir = new DirectoryInfo(Path.Combine(parentDir.FullName, GeneratedShaderDirectory));

        if (ShouldSkipCompilation(filePath, outputDir, force))
        {
            LogMessage($"Skipping {filePath.FullName} (unchanged)");
            return;
        }

        LogMessage($"Result directory: {outputDir.FullName}");

        string filenameWithoutExt = Path.GetFileNameWithoutExtension(filePath.Name);

        // Ensure output directory exists
        outputDir.Create();

        DirectoryInfo tempDir = Directory.CreateTempSubdirectory("ShaderPack_");
        try
        {
            LogMessage($"Intermediate results written to: {tempDir.FullName}");

            ShaderSourceKind shaderSourceKind = await DiscoverShaderAsync(filePath, tempDir);

            if (shaderSourceKind == ShaderSourceKind.Compute)
            {
                (FileInfo dependencyFile, ShaderReflection reflection, List<ShaderInstanceDto> shaderInstances) = await CompileTargetsAsync(
                    filePath,
                    tempDir,
                    "computeMain",
                    filenameWithoutExt);
                List<string> sourceDependencies = ReadSourceDependencies(filePath, dependencyFile);
                string sourceHash = CalculateSourceHash(filePath, sourceDependencies);
                if (reflection.Stage != ShaderStageDto.Compute)
                {
                    throw new ShaderCompilationException("Entry point 'computeMain' is not a compute shader.");
                }

                ReplaceGeneratedOutputs(tempDir, outputDir, filenameWithoutExt, shaderInstances);
                WriteComputeMetadata(
                    outputDir,
                    filenameWithoutExt,
                    reflection.BindingLayout,
                    shaderInstances,
                    sourceHash,
                    sourceDependencies,
                    reflection.ThreadCountX,
                    reflection.ThreadCountY,
                    reflection.ThreadCountZ);
                return;
            }

            Task<(FileInfo dependencyFile, ShaderReflection reflection, List<ShaderInstanceDto> shaderInstances)> vertexCompilation =
                CompileTargetsAsync(filePath, tempDir, "vertexMain", $"{filenameWithoutExt}.vertex");
            Task<(FileInfo dependencyFile, ShaderReflection reflection, List<ShaderInstanceDto> shaderInstances)> fragmentCompilation =
                CompileTargetsAsync(filePath, tempDir, "fragmentMain", $"{filenameWithoutExt}.fragment");
            // Both stages finish before the temporary directory they write to is deleted, even when one of them fails.
            await Task.WhenAll(vertexCompilation, fragmentCompilation);

            (FileInfo graphicsDependencyFile, ShaderReflection vertexReflection, List<ShaderInstanceDto> vertexShaders) = await vertexCompilation;
            List<string> graphicsSourceDependencies = ReadSourceDependencies(filePath, graphicsDependencyFile);
            string graphicsSourceHash = CalculateSourceHash(filePath, graphicsSourceDependencies);
            if (vertexReflection.Stage != ShaderStageDto.Vertex)
            {
                throw new ShaderCompilationException("Entry point 'vertexMain' is not a vertex shader.");
            }

            (FileInfo _, ShaderReflection fragmentReflection, List<ShaderInstanceDto> fragmentShaders) = await fragmentCompilation;
            if (fragmentReflection.Stage != ShaderStageDto.Fragment)
            {
                throw new ShaderCompilationException("Entry point 'fragmentMain' is not a fragment shader.");
            }

            ReplaceGeneratedOutputs(tempDir, outputDir, filenameWithoutExt, [.. vertexShaders, .. fragmentShaders]);
            WriteGraphicsMetadata(
                outputDir,
                filenameWithoutExt,
                vertexReflection.BindingLayout,
                vertexShaders,
                fragmentReflection.BindingLayout,
                fragmentShaders,
                graphicsSourceHash,
                graphicsSourceDependencies);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    // Every target compiles into the temporary directory first, so a failed target leaves the previous outputs untouched.
    // The metadata makes the cache valid, so this deletes it before the outputs change and the caller writes it after they
    // are all in place. A build interrupted in between then finds no metadata and recompiles.
    private static void ReplaceGeneratedOutputs(
        DirectoryInfo tempDir,
        DirectoryInfo outputDir,
        string filenameWithoutExt,
        IEnumerable<ShaderInstanceDto> shaderInstances)
    {
        File.Delete(Path.Combine(outputDir.FullName, $"{filenameWithoutExt}.metadata.json"));
        foreach (ShaderInstanceDto shaderInstance in shaderInstances)
        {
            File.Copy(Path.Combine(tempDir.FullName, shaderInstance.Filename), Path.Combine(outputDir.FullName, shaderInstance.Filename), overwrite: true);
        }
    }

    private void CleanupGeneratedFiles(DirectoryInfo sourceDirectory, DirectoryInfo outputDirectory)
    {
        if (!outputDirectory.Exists)
        {
            return;
        }

        HashSet<string> expectedFilenames = new HashSet<string>(PathComparer);
        foreach (FileInfo metadataFile in outputDirectory.GetFiles("*.metadata.json"))
        {
            string shaderName = metadataFile.Name[..^".metadata.json".Length];
            if (!File.Exists(Path.Combine(sourceDirectory.FullName, $"{shaderName}.slang")))
            {
                continue;
            }

            ShaderMetadataHeaderDto? metadata;
            try
            {
                metadata = JsonSerializer.Deserialize(
                    File.ReadAllText(metadataFile.FullName),
                    ShaderMetadataJsonContext.Default.ShaderMetadataHeaderDto);
            }
            catch (JsonException)
            {
                continue;
            }

            IEnumerable<string>? outputNames = metadata?.Kind == ShaderKindDto.Graphics
                ? new[] { "vertex", "fragment" }.SelectMany(stage =>
                    TargetFormats.Select(format =>
                        $"{shaderName}.{stage}.{TargetsWithExtensions[format]}"))
                : metadata?.Stage == ShaderStageDto.Compute
                    ? TargetFormats.Select(format => $"{shaderName}.{TargetsWithExtensions[format]}")
                    : null;
            if (outputNames == null)
            {
                continue;
            }

            expectedFilenames.Add(metadataFile.Name);
            expectedFilenames.UnionWith(outputNames);
        }

        HashSet<string> generatedExtensions = new HashSet<string>(
            TargetsWithExtensions.Values.Select(extension => $".{extension}"),
            PathComparer);
        foreach (FileInfo generatedFile in outputDirectory.GetFiles())
        {
            bool isGeneratedFile = generatedFile.Name.EndsWith(".metadata.json", StringComparison.OrdinalIgnoreCase) ||
                generatedExtensions.Contains(generatedFile.Extension);
            if (isGeneratedFile && !expectedFilenames.Contains(generatedFile.Name))
            {
                LogMessage($"Removing obsolete shader output: {generatedFile.FullName}");
                generatedFile.Delete();
            }
        }
    }
}
