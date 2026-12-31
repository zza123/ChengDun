using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;

namespace ChengDun {
    internal sealed class BaselineRow : INotifyPropertyChanged {
        public string Program {get;set;}
        public string Path {get;set;}
        public string Transport {get;set;}
        public string Address {get;set;}
        public string Target {get;set;}
        string state;
        public string State {
            get {return state;}
            set {if(state!=value){state=value;Notify("State");}}
        }
        public int Port {get;set;}
        public DateTime First {get;set;}
        public DateTime Last {get;set;}
        public event PropertyChangedEventHandler PropertyChanged;
        int samples;
        public int Samples {get {return samples;} set {samples=value;Notify("Samples");}}
        void Notify(string name) {
            var changed=PropertyChanged;
            if(changed!=null) changed(this,new PropertyChangedEventArgs(name));
        }
    }

    internal sealed class NetworkBaseline {
        internal const int Capacity=4096;
        const string StateObserving="观察中",StateBaseline="基线内",StateNew="新对端";
        readonly Dictionary<string,BaselineRow> rows=new Dictionary<string,BaselineRow>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,HashSet<string>> baselines=new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        // Track affected paths only, never grow a second set of endpoint records.
        readonly HashSet<string> incomplete=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal IEnumerable<string> IncompletePaths {get{return incomplete;}}
        internal int ReviewRevision {get;private set;}
        void Miss(string path) {
            Limited=true;
            if(incomplete.Count<Capacity && incomplete.Add(path))ReviewRevision++;
        }
        // Called only on a detached, newly decoded baseline. Preserve local confirmations
        // before folding in observations gathered while the file was unavailable.
        internal bool MergeSession(NetworkBaseline current) {
            foreach(var row in current.rows.Values.OrderByDescending(x=>x.State==StateBaseline)) {
                string endpoint=EndpointKey(row.Transport,row.Address,row.Port);
                string key=row.Path+"\u0001"+endpoint;
                bool accepted=row.State==StateBaseline;
                if(!rows.ContainsKey(key) && Full) {
                    if(accepted)return false;
                    Miss(row.Path);continue;
                }
                HashSet<string> group;
                if(!baselines.TryGetValue(row.Path,out group) && accepted) {
                    group=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    baselines[row.Path]=group;
                }
                if(accepted)group.Add(endpoint);
                rows[key]=new BaselineRow {Path=row.Path,Program=row.Program,Address=row.Address,
                    Transport=row.Transport,Port=row.Port,Target=row.Target,First=row.First,Last=row.Last,Samples=row.Samples,
                    State=group==null?StateObserving:group.Contains(endpoint)?StateBaseline:StateNew};
            }
            foreach(var path in current.incomplete)Miss(path);
            return true;
        }
        public bool Limited {get;private set;}
        public int Count {get {return rows.Count;}}
        public bool Full {get {return Count>=Capacity;}}
        internal BaselineRow[] Accepted {
            get {return rows.Values.Where(x=>x.State==StateBaseline).ToArray();}
        }
        internal static NetworkBaseline Restore(IEnumerable<Peer> accepted) {
            var model=new NetworkBaseline();
            foreach(var p in accepted) {
                string path,program,transport,address;int port;
                if(model.Full || !TryEndpoint(p,out path,out program,out transport,out address,out port) ||
                    !Signature.LocalPath(path) || !string.Equals(program,Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                var key=EndpointKey(transport,address,port);
                HashSet<string> set;
                if(!model.baselines.TryGetValue(path,out set)) {
                    set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    model.baselines.Add(path,set);
                }
                if(!set.Add(key)) throw new InvalidDataException();
                model.rows.Add(path+"\u0001"+key,new BaselineRow {Program=program,Path=path,Transport=transport,
                    Address=address,Port=port,State=StateBaseline,Target=address.IndexOf(':')>=0?"["+address+"]:"+port:address+":"+port});
            }
            return model;
        }

        static string PathKey(string path) {
            if(string.IsNullOrWhiteSpace(path)) return null;
            return path.Trim();
        }
        static string EndpointKey(string transport,string address,int port) {
            return transport+"|"+address+":"+port;
        }
        internal static bool Matches(BaselineRow row,Peer peer) {
            string path,program,transport,address;int port;
            return TryEndpoint(peer,out path,out program,out transport,out address,out port) &&
                string.Equals(row.Path,path,StringComparison.OrdinalIgnoreCase) && row.Transport==transport &&
                row.Address==address && row.Port==port;
        }
        static bool TryEndpoint(Peer p,out string path,out string program,out string transport,out string address,out int port) {
            path=null;program=null;transport=null;address=null;port=0;
            if(p==null) return false;
            if(p.Start==DateTime.MinValue) return false;
            if(string.IsNullOrWhiteSpace(p.Location)) return false;
            if(p.Port<1 || p.Port>65535) return false;
            if(!string.Equals(p.Scope,"公网",StringComparison.Ordinal)) return false;
            string tr=p.Transport;
            if(string.Equals(tr,"TCP",StringComparison.OrdinalIgnoreCase)) tr="TCP";
            else if(string.Equals(tr,"UDP",StringComparison.OrdinalIgnoreCase)) tr="UDP";
            else return false;
            if(string.IsNullOrWhiteSpace(p.Address)) return false;
            IPAddress ip;
            if(!IPAddress.TryParse(p.Address.Trim(),out ip)) return false;
            if(ip.IsIPv4MappedToIPv6) ip=ip.MapToIPv4();
            if(!TcpSnapshot.IsPublic(ip)) return false;
            string name=string.IsNullOrWhiteSpace(p.Program)?Path.GetFileName(p.Location.Trim()):p.Program.Trim();
            if(string.IsNullOrWhiteSpace(name)) return false;
            path=p.Location.Trim();
            program=name;
            transport=tr;
            address=ip.ToString();
            port=p.Port;
            return true;
        }
        public BaselineRow[] Observe(IEnumerable<Peer> peers,DateTime now) {
            var result=new List<BaselineRow>();
            if(peers==null) return result.ToArray();
            var round=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(Peer p in peers) {
                string path,program,transport,address;int port;
                if(!TryEndpoint(p,out path,out program,out transport,out address,out port)) continue;
                string pathKey=PathKey(path);
                string endpointKey=EndpointKey(transport,address,port);
                string key=pathKey+"\u0001"+endpointKey;
                if(!round.Add(key)) continue;
                BaselineRow row;
                HashSet<string> baseline;
                bool hasBaseline=baselines.TryGetValue(pathKey,out baseline);
                if(!rows.TryGetValue(key,out row)) {
                    if(rows.Count>=Capacity) { Miss(path); continue; }
                    ReviewRevision++;
                    row=new BaselineRow {
                        Program=program,Path=path,Transport=transport,Address=address,Port=port,
                        Target=address.IndexOf(':')>=0?"["+address+"]:"+port:address+":"+port,
                        State=StateObserving,First=now,Last=now,Samples=1
                    };
                    if(hasBaseline && !baseline.Contains(endpointKey)) {
                        row.State=StateNew;
                        result.Add(row);
                    } else if(hasBaseline) {
                        row.State=StateBaseline;
                    }
                    rows[key]=row;
                } else {
                    if(row.Samples==0)ReviewRevision++;
                    if(row.Samples==0 || now<row.First) row.First=now;
                    if(now>row.Last) row.Last=now;
                    row.Samples++;
                    if(hasBaseline) row.State=baseline.Contains(endpointKey)?StateBaseline:StateNew;
                    else row.State=StateObserving;
                }
            }
            return result.ToArray();
        }
        public BaselineRow[] Rows {get {
            var list=new List<BaselineRow>(rows.Values);
            return list.ToArray();
        }}
        public bool SetBaseline(string path) {
            string pathKey=PathKey(path);
            if(pathKey==null) return false;
            string trimmed=path.Trim();
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool found=false;
            foreach(BaselineRow row in rows.Values) {
                if(!string.Equals(row.Path,trimmed,StringComparison.OrdinalIgnoreCase)) continue;
                found=true;
                set.Add(EndpointKey(row.Transport,row.Address,row.Port));
                row.State=StateBaseline;
            }
            if(!found) return false;
            baselines[pathKey]=set;
            return true;
        }
        public bool ClearBaseline(string path) {
            string pathKey=PathKey(path);
            if(pathKey==null) return false;
            if(!baselines.Remove(pathKey)) return false;
            string trimmed=path.Trim();
            foreach(BaselineRow row in rows.Values)
                if(string.Equals(row.Path,trimmed,StringComparison.OrdinalIgnoreCase)) row.State=StateObserving;
            return true;
        }
        internal bool AcceptEndpoint(BaselineRow row) {
            if(row==null || !rows.ContainsValue(row)) return false;
            string path=PathKey(row.Path);
            HashSet<string> accepted;
            if(!baselines.TryGetValue(path,out accepted)) {
                accepted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                baselines.Add(path,accepted);
                foreach(var r in rows.Values)
                    if(string.Equals(r.Path,path,StringComparison.OrdinalIgnoreCase) && r!=row) r.State=StateNew;
            }
            accepted.Add(EndpointKey(row.Transport,row.Address,row.Port));
            row.State=StateBaseline;
            return true;
        }
        internal int RemoveProgram(string path) {
            var key=PathKey(path);
            if(key==null) return 0;
            var remove=rows.Where(pair=>string.Equals(pair.Value.Path,key,StringComparison.OrdinalIgnoreCase))
                .Select(pair=>pair.Key).ToArray();
            foreach(var item in remove) rows.Remove(item);
            baselines.Remove(key);
            incomplete.Remove(key);
            if(!Full) Limited=false;
            return remove.Length;
        }
        public void Reset() {
            rows.Clear();incomplete.Clear();
            baselines.Clear();
            Limited=false;
        }
    }
}
