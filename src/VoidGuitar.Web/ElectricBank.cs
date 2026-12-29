namespace VoidGuitar.Web;

public sealed record ElectricBank(string FileName, string GeneralFileName = "", string GuitarsFileName = "")
{
    public string Url => $"/audio/{FileName}";
    public string GeneralUrl => $"/audio/{GeneralFileName}";
    public string GuitarsUrl => $"/audio/{GuitarsFileName}";
}
