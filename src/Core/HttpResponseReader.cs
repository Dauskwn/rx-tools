using System;
using System.IO;
using System.Net;
using System.Text;

internal static class HttpResponseReader
{
    internal static string ReadResponseTextBounded(WebResponse resp, int maxBytes)
    {
        if (resp.ContentLength > maxBytes) throw new IOException("服务器响应体积超过上限");
        using (var st = resp.GetResponseStream())
        using (var ms = new MemoryStream())
        {
            if (st == null) return "";
            byte[] buf = new byte[16384];
            int n;
            while ((n = st.Read(buf, 0, buf.Length)) > 0)
            {
                if (ms.Length + n > maxBytes) throw new IOException("服务器响应体积超过上限");
                ms.Write(buf, 0, n);
            }
            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).TrimStart('\uFEFF');
        }
    }
}
