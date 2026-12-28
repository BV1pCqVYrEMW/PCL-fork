namespace PCLCS;

public static class LaunchUtils {

    public static string ExtractPatch(string patchFilePath, string outputDirectory) {
        Logger.Info($"选定的资源 {patchFilePath} 输出路径：{outputDirectory}");
        string fileName = PathUtils.GetLastPart(patchFilePath);
        string localFilePath = Path.Combine(outputDirectory, fileName);
        lock (ExtractPatchLock) {
            try {
                FileUtils.ExtractResources(patchFilePath, localFilePath, typeof(LaunchUtils));
            } catch (Exception ex) {
                if (!FileUtils.Exists(outputDirectory)) throw new FileNotFoundException($"释放 {patchFilePath} 失败", ex);
                Logger.Warn(ex, $"{patchFilePath} 文件释放失败，将尝试更换文件名重新生成");
                localFilePath = Path.Combine(outputDirectory, $"{PathUtils.GetFileNameWithoutExtension(fileName)}2.{PathUtils.GetExtension(fileName)}");
                try {
                    FileUtils.ExtractResources(patchFilePath, localFilePath, typeof(LaunchUtils));
                } catch (Exception ex2) {
                    throw new FileNotFoundException($"释放 {patchFilePath} 最终尝试失败", ex2);
                }
            }
        }
        return localFilePath;
    }
    private static readonly object ExtractPatchLock = new();

}
