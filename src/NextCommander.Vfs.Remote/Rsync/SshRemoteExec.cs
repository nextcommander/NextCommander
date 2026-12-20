using Renci.SshNet;

namespace NextCommander.Vfs.Remote.Rsync;

/// <summary>Commands on an SSH.NET client's exec channels (one channel per command).</summary>
internal sealed class SshRemoteExec(SshClient client) : IRemoteExec
{
    public Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var run = client.RunCommand(command);
            return (run.ExitStatus, run.Result);
        }, cancellationToken);

    public IRemoteProcess Start(string command) => new Running(client.CreateCommand(command));

    private sealed class Running : IRemoteProcess
    {
        private readonly SshCommand _command;
        private readonly Task _execution;
        private readonly Stream _input;

        public Running(SshCommand command)
        {
            _command = command;
            _execution = command.ExecuteAsync(CancellationToken.None);
            _input = command.CreateInputStream();
            Completion = WaitAsync();
        }

        private async Task<int?> WaitAsync()
        {
            try
            {
                await _execution.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is Renci.SshNet.Common.SshException or OperationCanceledException or ObjectDisposedException)
            {
                return null;
            }
            return _command.ExitStatus;
        }

        public Stream Input => _input;

        public Stream Output => _command.OutputStream;

        public Task<int?> Completion { get; }

        public string Error
        {
            get
            {
                try
                {
                    return _command.Error;
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    return string.Empty;
                }
            }
        }

        public void Cancel()
        {
            try
            {
                _command.CancelAsync(forceKill: false, millisecondsTimeout: 1000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or Renci.SshNet.Common.SshException)
            {
                // ended already
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!Completion.IsCompleted)
            {
                Cancel();
            }
            try
            {
                await Completion.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // the server did not answer the signal: the channel is closed below
            }
            await _input.DisposeAsync().ConfigureAwait(false);
            _command.Dispose();
        }
    }
}
