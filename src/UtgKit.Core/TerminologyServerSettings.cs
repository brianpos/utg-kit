namespace UtgKit.Core;

public class TerminologyServerSettings
{
    public const string SectionName = "Terminology";

    public string Server { get; set; } = "https://tx.fhir.org";
}
