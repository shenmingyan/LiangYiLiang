using System;
using System.IO;
using System.Reflection;

namespace LiangYiLiang.Installer;

internal static class PayloadProvider
{
    public const string ResourceName = "payload.zip";

    public static Stream OpenPayload()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            throw new FileNotFoundException("安装包里没有程序数据，请重新下载完整的安装程序。", ResourceName);
        }

        return stream;
    }
}
