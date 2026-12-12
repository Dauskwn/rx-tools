internal sealed class CustomEntry
{
    internal readonly string Title;
    internal readonly string Body;
    internal readonly string Id, Group;
    internal readonly bool Starred;

    internal CustomEntry(string title, string body, string id = null, string group = "", bool starred = false)
    {
        Title = title ?? "";
        Body = body ?? "";
        Id = id ?? System.Guid.NewGuid().ToString("N");
        Group = group;
        Starred = starred;
    }
}
