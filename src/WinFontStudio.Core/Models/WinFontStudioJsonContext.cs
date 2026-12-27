using System.Text.Json.Serialization;
using WinFontStudio.Core.Services;

namespace WinFontStudio.Core.Models;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(GeneratedPackageResult))]
public partial class WinFontStudioJsonContext : JsonSerializerContext
{
}

[JsonSerializable(typeof(FontOperation))]
internal partial class OperationJsonContext : JsonSerializerContext;
