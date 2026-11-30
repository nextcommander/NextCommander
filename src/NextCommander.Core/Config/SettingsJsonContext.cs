using System.Text.Json.Serialization;

namespace NextCommander.Core.Config;

/// <summary>
/// The settings' JSON metadata made at build time: built by reflection at every start it took ~0.3 s before the
/// window (AppSettings and its ~570 properties). Types it does not cover fall back to reflection
/// (<see cref="SettingsStore.JsonOptions"/>).
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, SettingsBackupInfo>))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
