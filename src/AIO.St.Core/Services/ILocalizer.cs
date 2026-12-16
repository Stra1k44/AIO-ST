namespace AIO.St.Core.Services;

public interface ILocalizer
{
    string L(string key);

    string this[string key] { get; }

    /// <summary>"ru" or "en" ("ru" is the default).</summary>
    string Culture { get; set; }
}
