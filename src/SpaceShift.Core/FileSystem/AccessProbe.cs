namespace SpaceShift.Core.FileSystem;

/// <summary>Finds out, without changing anything that stays, whether this process can write somewhere.</summary>
public static class AccessProbe
{
    /// <summary>Creates and at once deletes a hidden temporary file in <paramref name="directory"/>.</summary>
    public static bool CanWriteIn(string directory)
    {
        var probe = Path.Combine(directory, $".spaceshift-probe-{Guid.NewGuid():N}");
        try
        {
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
