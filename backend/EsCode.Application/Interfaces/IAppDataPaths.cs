namespace EsCode.Application.Interfaces;

/// <summary>
/// The one place that decides where application data lives (state database, key file, code indexes).
/// Nothing else may compute the data directory on its own.
/// </summary>
public interface IAppDataPaths
{
    /// <summary>Absolute path of the data directory. Reading this never creates it.</summary>
    string DataRoot { get; }

    /// <summary>True when the directory was set explicitly (environment variable or test) instead of the per-user default.</summary>
    bool IsOverridden { get; }

    /// <summary>Directory of the per-workspace-root code indexes: <c>&lt;DataRoot&gt;/index</c>.</summary>
    string IndexDirectory { get; }

    /// <summary>Creates <see cref="DataRoot"/> when missing and returns it.</summary>
    string EnsureDataRoot();

    /// <summary>Creates <see cref="IndexDirectory"/> when missing and returns it.</summary>
    string EnsureIndexDirectory();
}
