using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

internal static class CustomSamples
{
    internal const int BUILTIN_IMAGE_SAMPLE_VER = 1;
    internal const string BUILTIN_SAMPLE_GIF_TITLE = "唐蛇-直链GIF图样例";
    internal const string BUILTIN_SAMPLE_GIF_URL = "https://picui.ogmua.cn/s1/2026/12/08/6b170a55a206d.gif";
    internal const string BUILTIN_SAMPLE_STATIC_TITLE = "蛆猝死-本地静态图样例";
    internal const string BUILTIN_SAMPLE_STATIC_RES = "sample_qucusi.jpg";
    internal const string BUILTIN_SAMPLE_STATIC_REL = @"custom-images\sample_qucusi.jpg";

    internal static bool TryExtractBuiltinSampleStaticImage(string dataDir)
    {
        try
        {
            if (string.IsNullOrEmpty(dataDir)) return false;
            var asm = Assembly.GetExecutingAssembly();
            byte[] raw;
            using (var st = asm.GetManifestResourceStream(BUILTIN_SAMPLE_STATIC_RES))
            {
                if (st == null) return false;
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    raw = ms.ToArray();
                }
            }
            if (raw == null || raw.Length == 0) return false;

            string dst = Path.GetFullPath(Path.Combine(dataDir, BUILTIN_SAMPLE_STATIC_REL));
            string dir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            if (!File.Exists(dst) || new FileInfo(dst).Length == 0)
                File.WriteAllBytes(dst, raw);
            return File.Exists(dst) && new FileInfo(dst).Length > 0;
        }
        catch (Exception ex)
        {
            Native.Log("extract builtin sample image fail: " + ex.Message);
            return false;
        }
    }

    internal static bool MergeBuiltinImageSamples(ref string[] titles, ref string[] texts, string dataDir, out bool allReady)
    {
        allReady = true;
        if (titles == null) titles = new string[0];
        if (texts == null) texts = new string[0];

        int count = titles.Length;
        var ts = new List<string>(count + 2);
        var cs = new List<string>(count + 2);
        bool hasGif = false;
        bool hasStatic = false;

        for (int i = 0; i < count; i++)
        {
            string t = titles[i] ?? "";
            string b = (i < texts.Length && texts[i] != null) ? texts[i] : "";
            ts.Add(t);
            cs.Add(b);

            string tTrim = t.Trim();
            if (string.Equals(tTrim, BUILTIN_SAMPLE_GIF_TITLE, StringComparison.OrdinalIgnoreCase))
                hasGif = true;
            if (string.Equals(tTrim, BUILTIN_SAMPLE_STATIC_TITLE, StringComparison.OrdinalIgnoreCase))
                hasStatic = true;

            int k;
            string src;
            if (CustomBody.ParseCustomBody(b, out k, out src))
            {
                string srcTrim = (src ?? "").Trim();
                if (k == 2 && string.Equals(srcTrim, BUILTIN_SAMPLE_GIF_URL, StringComparison.OrdinalIgnoreCase))
                    hasGif = true;
                if (k == 1 && srcTrim.EndsWith(BUILTIN_SAMPLE_STATIC_RES, StringComparison.OrdinalIgnoreCase))
                    hasStatic = true;
            }
        }

        bool added = false;
        if (!hasGif)
        {
            ts.Add(BUILTIN_SAMPLE_GIF_TITLE);
            cs.Add(CustomBody.BuildUrlImageBody(BUILTIN_SAMPLE_GIF_URL));
            added = true;
        }
        if (!hasStatic)
        {
            if (TryExtractBuiltinSampleStaticImage(dataDir))
            {
                ts.Add(BUILTIN_SAMPLE_STATIC_TITLE);
                cs.Add(CustomBody.BuildLocalImageBody(BUILTIN_SAMPLE_STATIC_REL));
                added = true;
            }
            else
            {
                allReady = false;
            }
        }

        if (added)
        {
            titles = ts.ToArray();
            texts = cs.ToArray();
        }
        return added;
    }
}
