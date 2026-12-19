using System.Text;
using NextCommander.Platform.Linux;
using Serilog;
using Tmds.DBus.Protocol;

namespace NextCommander.App.Services;

/// <summary>
/// <c>org.freedesktop.FileManager1</c> on the session bus while NextCommander is the desktop's file manager (user's
/// request, 19 December 2026; <see cref="DefaultFileManager"/>): a browser's or another program's "Show in folder" calls
/// ShowFolders / ShowItems / ShowItemProperties with file:// URIs, handed to <see cref="Show"/> (the window opens the
/// folders, or the items' folders with the item under the cursor). Through Tmds.DBus.Protocol, which Avalonia's Linux
/// backend brings. Not yet tried on a real Linux desktop.
/// </summary>
public sealed class FileManagerBus : IPathMethodHandler, IDisposable
{
    private const string Interface = "org.freedesktop.FileManager1";

    private static readonly ReadOnlyMemory<byte> s_introspection = Encoding.UTF8.GetBytes("""
        <interface name="org.freedesktop.FileManager1">
          <method name="ShowFolders"><arg type="as" name="URIs" direction="in"/><arg type="s" name="StartupId" direction="in"/></method>
          <method name="ShowItems"><arg type="as" name="URIs" direction="in"/><arg type="s" name="StartupId" direction="in"/></method>
          <method name="ShowItemProperties"><arg type="as" name="URIs" direction="in"/><arg type="s" name="StartupId" direction="in"/></method>
        </interface>
        """);

    private DBusConnection? _connection;

    /// <summary>What the calls ask: the local paths, and whether their properties are wanted.</summary>
    public Func<IReadOnlyList<string>, bool, Task>? Show { get; set; }

    public string Path => "/org/freedesktop/FileManager1";

    public bool HandlesChildPaths => false;

    /// <summary>Takes the name on the session bus (false: another file manager holds it, or there is no bus).</summary>
    public async Task<bool> StartAsync()
    {
        try
        {
            var connection = new DBusConnection(DBusAddress.Session ?? throw new InvalidOperationException("No session bus."));
            await connection.ConnectAsync().ConfigureAwait(false);
            connection.AddMethodHandler(this);
            var taken = await connection.TryRequestNameAsync(DefaultFileManager.BusName, RequestNameOptions.ReplaceExisting).ConfigureAwait(false);
            if (!taken)
            {
                connection.Dispose();
                Log.Information("{Name} is held by another program", DefaultFileManager.BusName);
                return false;
            }
            _connection = connection;
            Log.Information("Answering {Name} on the session bus", DefaultFileManager.BusName);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warning(ex, "{Name} could not be taken", DefaultFileManager.BusName);
            return false;
        }
    }

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        if (context.IsDBusIntrospectRequest)
        {
            context.ReplyIntrospectXml([s_introspection], Array.Empty<string>());
            return ValueTask.CompletedTask;
        }
        if (request.InterfaceAsString != Interface || request.MemberAsString is not ("ShowFolders" or "ShowItems" or "ShowItemProperties"))
        {
            context.ReplyUnknownMethodError();
            return ValueTask.CompletedTask;
        }
        var reader = request.GetBodyReader();
        var paths = DefaultFileManager.PathsOf(reader.ReadArrayOfString());
        var properties = request.MemberAsString == "ShowItemProperties";
        if (!context.NoReplyExpected)
        {
            using var writer = context.CreateReplyWriter(null!);
            context.Reply(writer.CreateMessage());
        }
        if (paths.Count > 0 && Show is { } show)
        {
            _ = Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => show(paths, properties));
        }
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }
}
