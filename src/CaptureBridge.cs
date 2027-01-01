using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace ChengDun {
    internal sealed class CaptureBridge : IDisposable {
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle,out int pid);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle,out int pid);
        static string Executable {get{return Assembly.GetExecutingAssembly().Location;}}
        static string PipeName(Guid id){return "ChengDun.Capture."+id.ToString("N");}
        static PipeSecurity Access() {
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using(var id=WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(id.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            return acl;
        }
        internal static int Helper(string[] args,bool simulate=false) {
            Guid token;int owner;
            if(args.Length!=3 || !Guid.TryParseExact(args[1],"N",out token) || token==Guid.Empty ||
                !int.TryParse(args[2],out owner) || owner<=0)return 1;
#if !TEST
            if(simulate)return 1;
#endif
            if(!simulate && !TcpSnapshot.Admin)return 1;
            try {
                using(var parent=Process.GetProcessById(owner))
                using(var current=Process.GetCurrentProcess())
                using(var client=new NamedPipeClientStream(".",PipeName(token),PipeDirection.InOut,
                    PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
                    if(parent.SessionId!=current.SessionId ||
                        !String.Equals(parent.MainModule.FileName,Executable,StringComparison.OrdinalIgnoreCase))return 1;
                    client.Connect(5000);
                    int server;
                    if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out server) || server!=owner || parent.HasExited)return 1;
                    string folder=CaptureWire.ParseFolder(CaptureWire.Receive(client,8192));
#if TEST
                    if(simulate) {
                        if(folder!=@"C:\Examples\模拟目录")return 1;
                        while(!parent.HasExited) {
                            var sample=new CaptureSample{Signals=new[]{new Signal{Pid=owner,At=DateTime.UtcNow,Category="指定目录"}}};
                            CaptureWire.Send(client,CaptureWire.Encode(sample));Thread.Sleep(100);
                        }
                        return 0;
                    }
#endif
                    using(var capture=new Capture{Folder=folder}) {
                        capture.Start();
                        for(int i=0;i<80 && capture.Running && !capture.Ready && !parent.HasExited;i++)Thread.Sleep(100);
                        while(capture.Ready && capture.Running && !parent.HasExited) {
                            CaptureWire.Send(client,CaptureWire.Encode(capture.Sample()));
                            if(parent.WaitForExit(1000))break;
                        }
                    }
                    return 0;
                }
            }catch(Exception){return 1;}
        }
        readonly object gate=new object();
        readonly List<Signal> queue=new List<Signal>();
        volatile bool stopping;
        Thread thread;
        NamedPipeServerStream connection;
        int session,skipped,failures,lost,sourceSkipped,sourceFailures;
        bool active;
        string watchedPath;
        readonly Stopwatch heartbeat=new Stopwatch();
        internal volatile string Status="基础模式";
        internal bool Running {get{return thread!=null && thread.IsAlive;}}
        internal void Start(string folder,bool simulate=false) {
            if(Running)return;
            byte[] config=CaptureWire.Folder(folder);
            lock(gate) {
                watchedPath=folder;heartbeat.Reset();
                queue.Clear();active=false;stopping=false;sourceSkipped=sourceFailures=lost=0;session++;
                Status="等待增强监测授权";
            }
            thread=new Thread(()=>Run(config,simulate)){IsBackground=true,Name="ChengDun sample receiver"};
            thread.Start();
        }
        void Run(byte[] config,bool simulate) {
            try {
                Guid id=Guid.NewGuid();
                using(var pipe=new NamedPipeServerStream(PipeName(id),PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,8192,Access()))
                using(var current=Process.GetCurrentProcess()) {
                    lock(gate){if(stopping)return;connection=pipe;}
                    var info=new ProcessStartInfo(Executable,"--capture "+id.ToString("N")+" "+current.Id){
                        UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden};
#if TEST
                    if(simulate) {info.UseShellExecute=false;info.Verb="";info.CreateNoWindow=true;}
#endif
                    var connected=pipe.WaitForConnectionAsync();
                    using(var child=Process.Start(info)) {
                        int pid;
                        for(int i=0;i<100 && !connected.IsCompleted && !stopping && !child.HasExited;i++)connected.Wait(100);
                        if(stopping)return;
                        if(!connected.IsCompleted || !pipe.IsConnected || child.HasExited ||
                            !GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid) || pid!=child.Id)throw new IOException();
                        Status="正在启动独立采集";
                        CaptureWire.Send(pipe,config);
                        while(!stopping) {
                            var data=CaptureWire.Decode(CaptureWire.Receive(pipe));
                            lock(gate) {
                                if(stopping)return;
                                heartbeat.Restart();active=true;Status="增强模式 · 独立采集";
                                lost=data.Lost;
                                skipped+=Math.Max(0,data.Skipped-sourceSkipped);
                                failures+=Math.Max(0,data.Failures-sourceFailures);
                                sourceSkipped=data.Skipped;sourceFailures=data.Failures;
                                foreach(var item in data.Signals) {
                                    if(queue.Count<8192)queue.Add(item);
                                    else skipped++;
                                }
                            }
                        }
                    }
                }
            } catch(Exception ex) {
                lock(gate) {
                    var win=ex as Win32Exception;
                    if(win!=null && win.NativeErrorCode==1223)Status="已取消授权 · 基础模式";
                    else if(!stopping){failures++;Status="独立采集不可用 · 已回到基础模式";}
                }
            } finally {
                lock(gate) {
                    active=false;queue.Clear();connection=null;
                    if(stopping)Status="基础模式";
                }
            }
        }
        internal CaptureSample Sample(CaptureSample dns) {
            lock(gate) {
                if(active && heartbeat.ElapsedMilliseconds>6000){
                    active=false;failures++;Status="增强采样超时 · 等待恢复";
                }
                dns.WatchedPath=active?watchedPath:null;
                dns.Session=active?session:0;dns.Signals=queue.ToArray();queue.Clear();
                dns.Skipped+=skipped;dns.Failures+=failures;dns.Lost=active?lost:0;
                return dns;
            }
        }
        internal void Stop() {
            NamedPipeServerStream pipe;
            lock(gate){stopping=true;active=false;queue.Clear();pipe=connection;Status="基础模式";}
            if(pipe!=null)pipe.Dispose();
        }
        public void Dispose(){Stop();if(Running)thread.Join(1200);}
    }
}
