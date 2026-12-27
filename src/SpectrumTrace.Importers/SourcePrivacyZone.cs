namespace SpectrumTrace.Importers;

/// <summary>A zone that an imported file brings along, as the file has it. Nothing about it has been checked.</summary>
public sealed record SourcePrivacyZone(string Name, double Latitude, double Longitude, double RadiusMeters);
