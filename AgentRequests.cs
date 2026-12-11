using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Cocorico
{
    sealed class AgentJob : SafeHandleZeroOrMinusOneIsInvalid
    {
        [DllImport("kernel32", SetLastError = true)]
        static extern AgentJob CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetInformationJobObject(AgentJob job, int kind, IntPtr info, uint size);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool AssignProcessToJobObject(AgentJob job, IntPtr process);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        AgentJob() : base(true) { }
        protected override bool ReleaseHandle() { return CloseHandle(handle); }

        internal static AgentJob Create()
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            if (job.IsInvalid) throw new Win32Exception();
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, zeroed except for KillOnJobClose.
            int size = IntPtr.Size == 8 ? 144 : 112;
            IntPtr info = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, info, size);
                Marshal.WriteInt32(info, 16, 0x2000);
                if (!SetInformationJobObject(job, 9, info, (uint)size)) throw new Win32Exception();
                return job;
            }
            catch { job.Dispose(); throw; }
            finally { Marshal.FreeHGlobal(info); }
        }

        internal void Attach(Process process)
        {
            if (AssignProcessToJobObject(this, process.Handle)) return;
            var error = new Win32Exception();
            if (process.HasExited) return;
            try { process.Kill(); } catch (InvalidOperationException) { }
            throw error;
        }
    }

    sealed partial class App
    {
        CancellationTokenSource agentRequest;
        DispatcherTimer agentClock;
        Action deferredAgentResult, onAgentCancel;

        bool RunAgentRequest<T>(string title, Func<CancellationToken, T> action, Action<T> completed, Action<Exception> failed, Action canceled = null)
        {
            if (agentRequest != null || copying) { Status("Ya hay una operación en curso."); return false; }
            var request = new CancellationTokenSource();
            agentRequest = request;
            onAgentCancel = canceled;
            deferredAgentResult = null;
            Get<Button>("OpenAgentResult").Visibility = Visibility.Collapsed;
            Get<Button>("CancelAgent").Visibility = Visibility.Visible;
            var clock = Stopwatch.StartNew();
            var elapsed = Get<TextBlock>("AgentElapsed");
            elapsed.Text = title + " · 0:00";
            agentClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            agentClock.Tick += (s, e) => elapsed.Text = title + " · " + clock.Elapsed.ToString(@"m\:ss");
            agentClock.Start();
            Work(() => action(request.Token), result =>
            {
                bool current = ReferenceEquals(request, agentRequest);
                if (current) ClearAgentRequest();
                request.Dispose();
                if (current && !closing) completed(result);
            }, error =>
            {
                bool current = ReferenceEquals(request, agentRequest);
                if (current) ClearAgentRequest();
                request.Dispose();
                if (current && !closing) failed(error);
            });
            return true;
        }

        void ClearAgentRequest()
        {
            agentRequest = null;
            onAgentCancel = null;
            if (agentClock != null) agentClock.Stop();
            Get<TextBlock>("AgentElapsed").Text = "";
            Get<Button>("CancelAgent").Visibility = Visibility.Collapsed;
        }

        void CancelAgentRequest()
        {
            var request = agentRequest;
            if (request == null) return;
            var canceled = onAgentCancel;
            ClearAgentRequest();
            request.Cancel();
            if (canceled != null) canceled();
            Status("Solicitud cancelada.");
        }

        void OfferAgentResult(Action action)
        {
            deferredAgentResult = action;
            Get<Button>("OpenAgentResult").Visibility = Visibility.Visible;
        }

        void OpenDeferredAgentResult()
        {
            var action = deferredAgentResult;
            if (action == null || copying) return;
            deferredAgentResult = null;
            Get<Button>("OpenAgentResult").Visibility = Visibility.Collapsed;
            action();
        }
    }
}

