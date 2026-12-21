using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Map=System.Collections.Generic.Dictionary<string,object>;
[assembly:AssemblyCompany("Hayden Productions")]
[assembly:AssemblyProduct("HouseHue")]
[assembly:AssemblyTitle("HouseHue • Hayden Productions")]
[assembly:AssemblyVersion("2.1.1.0")]

class Bridge {
 public string ip,key,pin;
 public static string Json(object o){return new JavaScriptSerializer().Serialize(o);}
 public object[] Call(string path,string body=null){
  var r=(HttpWebRequest)WebRequest.Create("https://"+ip+path);
  r.Proxy=null;r.AllowAutoRedirect=false;r.KeepAlive=false;r.Timeout=r.ReadWriteTimeout=4000;
  r.ServerCertificateValidationCallback=(s,c,ch,e)=>{
   string hash=Convert.ToBase64String(SHA256.Create().ComputeHash(c.GetRawCertData()));
   if(pin==null && key==null)pin=hash;
   return pin==hash;
  };
  if(key!=null)r.Headers["hue-application-key"]=key;
  if(body!=null){
   r.Method=path=="/api"?"POST":"PUT";r.ContentType="application/json";
   var bytes=Encoding.UTF8.GetBytes(body);r.ContentLength=bytes.Length;
   using(var stream=r.GetRequestStream())stream.Write(bytes,0,bytes.Length);
  }
  using(var response=r.GetResponse())
  using(var reader=new StreamReader(response.GetResponseStream())){
   var data=new JavaScriptSerializer{MaxJsonLength=8388608}.DeserializeObject(reader.ReadToEnd());
   if(data is object[])return (object[])data;
   var d=(Map)data;
   var errors=(object[])d["errors"];
   if(errors.Length>0)throw new Exception(Json(errors));
   return (object[])d["data"];
  }
 }
 // Read only status metadata. Never persist the Hue resource response.
 public static string Health(object[] data,string rid){
  var rows=data.Cast<Map>().ToList();
  if(String.IsNullOrEmpty(rid))return "Bridge online   /   Choose a group";
  Func<Map,string,string> get=(m,k)=>m!=null&&m.ContainsKey(k)?m[k] as string:null;
  Func<Map,string,string> owner=(m,k)=>m.ContainsKey("owner")?get(m["owner"] as Map,k):null;
  var target=rows.FirstOrDefault(m=>get(m,"id")==rid&&get(m,"type")=="grouped_light");
  if(target==null)return "Bridge online   /   Group missing. Reconnect.";
  var parent=rows.FirstOrDefault(m=>get(m,"id")==owner(target,"rid")&&m.ContainsKey("children"));
  if(parent==null)return "Bridge online   /   Membership unknown";
  var members=new HashSet<string>(((object[])parent["children"]).Cast<Map>().Select(c=>get(c,"rid")));
  var links=new Dictionary<string,string>();
  foreach(var m in rows.Where(m=>get(m,"type")=="zigbee_connectivity")){
   string id=owner(m,"rid");if(id!=null)links[id]=get(m,"status");
  }
  int total=0,offline=0,unknown=0;
  foreach(var light in rows.Where(m=>get(m,"type")=="light")){
   string dev=owner(light,"rid"),state;
   if(!members.Contains(get(light,"id"))&&!members.Contains(dev))continue;
   total++;
   if(dev==null||!links.TryGetValue(dev,out state))unknown++;
   else if(state=="disconnected"||state=="connectivity_issue")offline++;
   else if(state!="connected")unknown++;
  }
  return "Bridge online   /   "+total+" lights   •   "+offline+" offline or impaired   •   "+unknown+" unknown";
 }
 public void Pair(){
  var item=(Map)Call("/api","{\"devicetype\":\"househue#hayden\"}")[0];
  if(!item.ContainsKey("success"))throw new Exception("Press the bridge link button and try again.");
  key=(string)((Map)item["success"])["username"];
 }
 public const string Root="/clip/v2/resource/";
 public Dictionary<string,string> Groups(){
  var g=new Dictionary<string,string>();
  foreach(string type in new[]{"zone","room"})
   foreach(Map room in Call(Root+type))
    foreach(Map svc in (object[])room["services"])
     if((string)svc["rtype"]=="grouped_light")
      g.Add(type.ToUpper()+"  /  "+((Map)room["metadata"])["name"]+"  #"+(g.Count+1),(string)svc["rid"]);
  if(g.Count==0)throw new Exception("Create a room or zone in Hue first.");
  return g;
 }
}
class Receiver {
 public UdpClient udp;
 public int universe,address;
 public IPAddress source;
 public string target,last;
 public DateTime seen,next;
 public int frames;
 readonly bool sacn;
 public bool ended;
 public Receiver(IPAddress local,IPAddress sender,int u,int a,int port=6454,bool useSacn=false){
  sacn=useSacn;
  source=sender;universe=u;address=a;
  udp=new UdpClient(AddressFamily.InterNetwork);
  try{
   udp.Client.ExclusiveAddressUse=sacn;
   if(!sacn)udp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
   udp.Client.Bind(new IPEndPoint(local,port));
  }catch{udp.Close();throw;}
 }
 static double Linear(int n){double v=n/255.0;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}
 public static string State(byte[] f){
  int duration=f[6]>=128?0:f[5]*100;
  bool power=f[0]>0&&f[6]<128;
  var d=new Map{{"on",new {on=power}},{"dynamics",new {duration}}};
  if(power){
   d["dimming"]=new {brightness=Math.Max(1,Math.Round(f[0]*1000.0/255)/10)};
   double r=Linear(f[1]),g=Linear(f[2]),b=Linear(f[3]);
   double x=.664511*r+.154324*g+.162028*b,y=.283881*r+.668433*g+.047685*b,z=.000088*r+.07231*g+.986039*b;
   if(x+y+z==0)d["color_temperature"]=new {mirek=Math.Round(153+347.0*f[4]/255)};
   else d["color"]=new {xy=new {x=x/(x+y+z),y=y/(x+y+z)}};
  }
  return Bridge.Json(d);
 }
 public byte[] current;
 public void Poll(){
  for(int i=0;i<100 && udp.Available>0;i++){
   IPEndPoint remote=null;var p=udp.Receive(ref remote);
   if(!remote.Address.Equals(source))continue;
   int offset;
   if(sacn){
    // E1.31 data packets, start code zero. Ignore preview, sync and non-level data.
    if(p.Length<126 || p[0]!=0 || p[1]!=16 || p[2]!=0 || p[3]!=0 ||
       Encoding.ASCII.GetString(p,4,12)!="ASC-E1.17\0\0\0" ||
       BitConverter.ToUInt32(p,18)!=0x04000000 || BitConverter.ToUInt32(p,40)!=0x02000000 ||
       (p[112]&128)!=0 || p[113]*256+p[114]!=universe ||
       p[117]!=2 || p[118]!=161 || p[119]!=0 || p[120]!=0 || p[121]!=0 || p[122]!=1 || p[125]!=0)continue;
    int slots=256*p[123]+p[124]-1;
    if(slots<address+6||slots>512||p.Length!=126+slots)continue;
    if((p[112]&64)!=0){ended=true;seen=DateTime.MinValue;current=null;target=null;continue;}
    offset=125;
   }else{
    if(p.Length<18||Encoding.ASCII.GetString(p,0,8)!="Art-Net\0"||
      p[8]!=0||p[9]!=80||256*p[10]+p[11]<14||p[14]+256*p[15]!=universe)continue;
    int len=p[16]*256+p[17];
    if(len<address+6||len>512||p.Length<18+len)continue;
    offset=17;
   }
   frames++;seen=DateTime.UtcNow;
   var f=p.Skip(offset+address).Take(7).ToArray();
   if(current==null||!current.SequenceEqual(f)){current=f;target=State(f);}
  }
 }
 public bool Due(){
  return current!=null && target!=last && (DateTime.UtcNow-seen).TotalSeconds<5 &&
    (DateTime.UtcNow>=next || current[6]>=128 || (current[0]==0&&current[5]==0));
 }
}
class PanelApp:Form {
 TextBox local,sender,bridge;
 NumericUpDown uni,addr;
 ComboBox group;
 Button pair,find,live,stop;
 Label status,meter,detail;
 Receiver rx;
 Bridge hue;
 Dictionary<string,string> groups;
 bool busy,sending,isLive;
 string route;
 DateTime retry;
 string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hayden Productions","HouseHue.dat");
 Color ink=Color.FromArgb(20,24,31),muted=Color.FromArgb(82,96,113),blue=Color.FromArgb(15,75,175);
 T Add<T>(T c,int x,int y,int w,int h) where T:Control {c.SetBounds(x,y,w,h);Controls.Add(c);return c;}
 Label L(string t,int x,int y,int w,int h,float size=10,bool bold=false){
  return Add(new Label{Text=t,ForeColor=bold?ink:muted,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),TextAlign=ContentAlignment.MiddleLeft},x,y,w,h);
 }
 Button B(string t,int x,int y,int w,Color color){
  var c=Add(new Button{Text=t,FlatStyle=FlatStyle.Flat,BackColor=color,ForeColor=Color.White,Cursor=Cursors.Hand},x,y,w,40);
  c.EnabledChanged+=(s,e)=>c.BackColor=c.Enabled?color:Color.FromArgb(237,240,244);
  c.FlatAppearance.BorderSize=0;return c;
 }
 string savedGroup="";
 Panel settings;
 ComboBox protocol;
 bool activeSacn;
 string ProtocolName {get{return activeSacn?"sACN":"Art-Net";}}
 Button options;
 bool demoMode;
 Label help;
 NotifyIcon tray;
 Label health;
 CheckBox launch;
 bool quitting,checking,signal;
 int generation;
 DateTime nextHealth;
 string logPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hayden Productions","HouseHue.log");
 string diagnosticError="";
 const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
 static string Reason(Exception e){
  var web=e as WebException;var sock=e as SocketException;
  if(web!=null)return web.Status.ToString()+(web.Response is HttpWebResponse?" HTTP "+(int)((HttpWebResponse)web.Response).StatusCode:"");
  if(sock!=null)return sock.SocketErrorCode.ToString();
  return e.GetType().Name;
 }
 void Log(string line){
  if(demoMode)return;
  try{
   Directory.CreateDirectory(Path.GetDirectoryName(logPath));
   if(File.Exists(logPath)&&new FileInfo(logPath).Length>512*1024){
    File.Delete(logPath+".old");File.Move(logPath,logPath+".old");
   }
   File.AppendAllText(logPath,DateTime.UtcNow.ToString("o")+" "+line+Environment.NewLine);
  }catch{diagnosticError="History unavailable. Check local storage.";}
 }
 string Snapshot(){
  return "HouseHue 2.1.1   "+Environment.OSVersion+"   CLR "+Environment.Version+
   "\r\n"+ProtocolName+" universe="+activeU+" address="+activeA+
   " samePC="+(activeLocal==activeSender)+" frames="+(rx==null?0:rx.frames)+
   " fresh="+Fresh()+" live="+isLive+" startup="+launch.Checked+"\r\n"+health.Text+"\r\n"+diagnosticError+"\r\n";
 }
 string Report(){
  string report=Snapshot();
  foreach(string f in new[]{logPath+".old",logPath})if(File.Exists(f))report+=File.ReadAllText(f);
  return report;
 }
 void Export(){
  using(var d=new SaveFileDialog{FileName="HouseHue-diagnostics-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",Filter="Text file|*.txt"}){
   if(d.ShowDialog(this)!=DialogResult.OK)return;
   try{
    File.WriteAllText(d.FileName,Report());
    MessageBox.Show(this,"Saved. Attach the text file to your support message.","HouseHue");
   }catch{MessageBox.Show(this,"Could not save the log. Try another folder.");}
  }
 }
 void Restore(){
  Show();WindowState=FormWindowState.Normal;if(!Screen.AllScreens.Any(d=>d.WorkingArea.IntersectsWith(Bounds)))CenterToScreen();BringToFront();Activate();
 }
 const string VersionLabel="2.1.1";
 Button white;
 bool overridePending,manual,bridgeFault,portFault,delayed,hadSignal,connectionFailed;
 string adapterId="";
 DateTime nextNetwork,nextPair;
 int failures;
 Icon[] badges;
 int badge=-1;
 [System.Runtime.InteropServices.DllImport("kernel32.dll")]
 static extern uint SetThreadExecutionState(uint flags);
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool DestroyIcon(IntPtr handle);
 static bool WindowsOS {get{return Environment.OSVersion.Platform==PlatformID.Win32NT;}}
 void SetLive(bool value){
  if(isLive==value)return;
  isLive=value;
  if(WindowsOS && SetThreadExecutionState(value?0x80000001u:0x80000000u)==0)Log("Sleep request failed");
 }
 Icon Badge(Color color){
  using(var bmp=new Bitmap(32,32))using(var g=Graphics.FromImage(bmp)){
   g.DrawIcon(Icon,new Rectangle(0,0,32,32));
   g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
   g.FillEllipse(Brushes.White,13,13,19,19);
   using(var brush=new SolidBrush(color))g.FillEllipse(brush,15,15,15,15);
   var ptr=bmp.GetHicon();
   try{return (Icon)Icon.FromHandle(ptr).Clone();}finally{DestroyIcon(ptr);}
  }
 }
 void Indicate(){
  if(tray==null)return;
  int state=portFault||bridgeFault||connectionFailed||(hadSignal&&!Fresh())?2:isLive?1:0;
  if(state!=badge&&badges!=null){tray.Icon=badges[state];badge=state;}
  string t="HouseHue | "+(isLive?"LIVE":manual?"Manual white":"Preview")+" | "+(state==2?"Check status":Fresh()?"Signal OK":"Waiting");
  if(tray.Text!=t)tray.Text=t;
 }
 static readonly string WhiteCommand=Bridge.Json(new {on=new {on=true},dimming=new {brightness=100},color_temperature=new {mirek=333},dynamics=new {duration=0}});
 async void FullWhite(){
  if(overridePending||busy||group.SelectedIndex<0||hue==null)return;
  SetLive(false);manual=true;overridePending=true;RefreshButtons();
  string dest=Bridge.Root+"grouped_light/"+groups[group.Text];
  Log("Full white requested");detail.Text="Sending full white. Console control paused.";
  try{
   while(sending)await Task.Delay(30);
   if(IsDisposed)return;
   await Task.Run(()=>hue.Call(dest,WhiteCommand));
   Log("Full white acknowledged");detail.Text="Full white acknowledged. Check the room. Start live control to return to MA3.";
   connectionFailed=false;InvalidateHealth();
  }catch(Exception ex){
   manual=false;connectionFailed=true;Log("Override failed "+Reason(ex));
   detail.Text="Full white unconfirmed. Check the room and use independent controls.";
   InvalidateHealth();
  }finally{overridePending=false;RefreshButtons();}
 }
 static Dictionary<string,string> Addresses(){
  var map=new Dictionary<string,string>();
  foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()){
   if(nic.OperationalStatus!=System.Net.NetworkInformation.OperationalStatus.Up)continue;
   foreach(var a in nic.GetIPProperties().UnicastAddresses){
    if(a.Address.AddressFamily!=AddressFamily.InterNetwork)continue;
    string ip=a.Address.ToString();
    if(!ip.StartsWith("169.254."))map[ip]=nic.Id;
   }
  }
  return map;
 }
 static string Replacement(Dictionary<string,string> ips,string old,string id){
  if(ips.ContainsKey(old)||String.IsNullOrEmpty(id))return old;
  var choices=ips.Where(kv=>kv.Value==id).Select(kv=>kv.Key).ToArray();
  return choices.Length==1?choices[0]:old;
 }
 void Network(){
  if(demoMode||settings.Visible||busy||sending||overridePending||DateTime.UtcNow<nextNetwork)return;
  nextNetwork=DateTime.UtcNow.AddSeconds(10);
  try{
   var ips=Addresses();
   string changed=Replacement(ips,activeLocal,adapterId);
   if(changed!=activeLocal){
    SetLive(false);
    local.Text=changed;if(activeLocal==activeSender)sender.Text=changed;
    Log("Adapter IP changed");Listen();
    if(rx!=null)Save();
    detail.Text="PC address changed. Update the MA3 unicast destination to "+activeLocal+" and verify Preview.";
   }else if(rx==null||(!Fresh()&&ips.ContainsKey(activeLocal)&&hadSignal&&!manual)){
    SetLive(false);Listen();hadSignal=false;portFault=true;
   }
  }catch{Log("Adapter check failed");}
  if(!isLive&&hue!=null&&bridge.Text.Trim()==hue.ip&&DateTime.UtcNow>=nextPair&&
    (groups==null||connectionFailed))Connect();
 }
 static void Crash(Exception ex){
  try{
   string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hayden Productions");
   Directory.CreateDirectory(dir);
   var frames=new System.Diagnostics.StackTrace(ex,false).GetFrames();
   string methods=frames==null?"":String.Join(" > ",frames.Take(8).Select(f=>f.GetMethod().Name));
   File.AppendAllText(Path.Combine(dir,"HouseHue.log"),DateTime.UtcNow.ToString("o")+" Crash "+Reason(ex)+" "+methods+Environment.NewLine);
  }catch{}
 }
 void Desktop(bool startup){
  health=L("Bridge not connected",30,528,630,30,10,true);
  Add(new Panel{BackColor=Color.Gainsboro},30,565,630,1);
  launch=Add(new CheckBox{Text="Launch with Windows"},30,584,225,35);
  var export=B("Save diagnostics",447,580,213,ink);
  export.Click+=(s,e)=>Export();
  var hide=B("Hide to tray",258,580,170,blue);
  if(demoMode)return;
  Log("Launch 2.1.1 startup="+startup);
  string command="\""+Application.ExecutablePath+"\" --startup";
  try{
   using(var k=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunPath))launch.Checked=k!=null&&(string)k.GetValue("HouseHue")==command;
  }catch{launch.Enabled=false;Log("Startup read failed");}
  launch.Click+=(s,e)=>{
   try{
    using(var k=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunPath)){
     if(launch.Checked)k.SetValue("HouseHue",command);else k.DeleteValue("HouseHue",false);
    }
    Log("Launch at sign-in="+launch.Checked);
   }catch(Exception ex){launch.Checked=!launch.Checked;Log("Startup write "+Reason(ex));MessageBox.Show("Windows could not change this startup setting.");}
  };
  var menu=new ContextMenuStrip();
  menu.Items.Add("Open HouseHue",null,(s,e)=>Restore());
  menu.Items.Add("Save diagnostics",null,(s,e)=>{Restore();Export();});
  menu.Items.Add("Exit HouseHue",null,(s,e)=>{quitting=true;Close();});
  tray=new NotifyIcon{Icon=Icon,Text="HouseHue | Preview",ContextMenuStrip=menu,Visible=true};
  if(WindowsOS)try{badges=new[]{Badge(Color.Orange),Badge(Color.LimeGreen),Badge(Color.Red)};}catch{Log("Tray color unavailable");}
  tray.DoubleClick+=(s,e)=>Restore();
  hide.Click+=(s,e)=>Hide();
  Resize+=(s,e)=>{if(WindowState==FormWindowState.Minimized)Hide();};
  FormClosing+=(s,e)=>{
   if(e.CloseReason!=CloseReason.UserClosing)return;
   if(!quitting){e.Cancel=true;Hide();return;}
   if((isLive||sending||overridePending)&&MessageBox.Show("Exit and stop live control? The last look will remain.","HouseHue",MessageBoxButtons.YesNo)!=DialogResult.Yes){e.Cancel=true;quitting=false;}
  };
  FormClosed+=(s,e)=>{SetLive(false);Log("Exit");tray.Visible=false;tray.Dispose();if(badges!=null)foreach(var b in badges)b.Dispose();menu.Dispose();};
  if(startup)Shown+=(s,e)=>Hide();
 }
 void HealthText(string message){
  if(health.Text!=message)Log("Health "+message);
  health.Text=message;
  health.ForeColor=message.Contains("unavailable")||message.Contains("failed")||message.Contains("missing")||
    (message.Contains("offline")&&!message.Contains("•   0 offline"))?Color.Firebrick:ink;
  bridgeFault=health.ForeColor==Color.Firebrick;
 }
 async void MonitorBridge(){
  if(checking||busy||sending||overridePending||hue==null||hue.ip!=bridge.Text.Trim()||DateTime.UtcNow<nextHealth)return;
  int version=generation;var h=hue;string id=group.SelectedIndex<0?"":savedGroup;
  checking=true;nextHealth=DateTime.UtcNow.AddSeconds(30);
  try{
   string value=await Task.Run(()=>Bridge.Health(h.Call("/clip/v2/resource"),id));
   if(!IsDisposed&&generation==version){HealthText(value);if(group.SelectedIndex>=0)connectionFailed=false;}
  }catch(Exception ex){
   if(!IsDisposed&&generation==version){HealthText("Bridge health unavailable   /   "+Reason(ex));Log("Health check failed "+Reason(ex));if(!isLive)connectionFailed=true;}
  }finally{checking=false;}
 }
 void InvalidateHealth(){generation++;nextHealth=DateTime.MinValue;HealthText(hue==null||bridge.Text.Trim()!=hue.ip?"Bridge not connected":"Checking bridge…");}
 public PanelApp(bool demo,bool startup){
  demoMode=demo;
  Text="HouseHue   /   Hayden Productions";Font=new Font("Segoe UI",10);
  ClientSize=new Size(690,640);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
  BackColor=Color.White;StartPosition=FormStartPosition.CenterScreen;
  Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  Add(new PictureBox{Image=Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("D.png")),SizeMode=PictureBoxSizeMode.Zoom},24,20,70,70);
  L("HouseHue",106,16,300,46,23,true);L("H A Y D E N   P R O D U C T I O N S",109,61,320,23,9);
  L("v"+VersionLabel,356,29,95,36,10);
  options=B("Console settings",485,34,175,ink);
  Add(new Panel{BackColor=Color.Gainsboro},30,103,630,1);
  L("1    Connect the Hue Bridge",30,115,550,34,13,true);
  bridge=Add(new TextBox(),30,166,205,30);
  find=B("Find bridge",247,157,181,blue);pair=B("Connect",440,157,220,ink);
  help=L("Click Find bridge, press the button on the bridge, then click Connect.",30,202,630,48,10);
  L("2    Choose the lights",30,254,500,32,13,true);
  group=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},30,296,630,30);
  status=L("Starting preview…",30,348,630,32,12,true);
  meter=L("",30,381,630,30);
  live=B("Start live control",30,426,220,Color.FromArgb(0,125,83));
  stop=B("Stop live control",262,426,190,Color.FromArgb(173,37,56));
  white=B("Full white",464,426,196,Color.FromArgb(151,86,12));
  white.Click+=(s,e)=>FullWhite();
  detail=L("Preview only. The lights will stay as they are until you start live control.",30,471,630,54,10);
  settings=Add(new Panel{BackColor=Color.White,Visible=false},0,105,690,465);
  Desktop(startup);
  string host="127.0.0.1";
  if(!demo)try{
   using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){
    socket.Connect("192.0.2.1",9);host=((IPEndPoint)socket.LocalEndPoint).Address.ToString();
   }
  }catch{try{host=Dns.GetHostAddresses(Dns.GetHostName()).First(i=>i.AddressFamily==AddressFamily.InterNetwork).ToString();}catch{}}
  var labels=new[]{L("Console settings",30,6,270,44,15,true),L("This PC",30,80,190,24),L("MA3 sender",245,80,180,24),L("Universe",445,80,100,24),L("Address",560,80,100,24),L("Use the same address for both fields when MA3 runs here. In MA3 choose Output Unicast and set the destination to This PC. Match the universe above.",30,155,620,75)};
  protocol=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},313,16,347,32);
  protocol.Items.AddRange(new object[]{"sACN  /  Recommended for onPC","Art-Net  /  Legacy"});
  protocol.SelectedIndex=0;
  var same=B("Use this PC for MA3",30,320,290,ink);
  var ips=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},345,325,315,32);
  ips.Items.Add(host);
  try{foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()){
   if(nic.OperationalStatus!=System.Net.NetworkInformation.OperationalStatus.Up)continue;
   foreach(var a in nic.GetIPProperties().UnicastAddresses)
    if(a.Address.AddressFamily==AddressFamily.InterNetwork&&!ips.Items.Contains(a.Address.ToString()))ips.Items.Add(a.Address.ToString());
  }}catch{}
  ips.SelectedIndex=0;
  same.Click+=(s,e)=>{local.Text=sender.Text=ips.Text;};
  var tip=L("Pick the MA3 network address on the right, then click Use this PC for MA3.",30,375,630,50,9);
  local=Add(new TextBox{Text=host},30,110,200,30);sender=Add(new TextBox{Text=host},245,110,185,30);
  uni=Add(new NumericUpDown{Maximum=32767},445,110,100,30);
  addr=Add(new NumericUpDown{Minimum=1,Maximum=506,Value=1},560,110,100,30);
  protocol.SelectedIndexChanged+=(s,e)=>{uni.Minimum=protocol.SelectedIndex==0?1:0;uni.Maximum=protocol.SelectedIndex==0?63999:32767;uni.Value=uni.Minimum;};
  uni.Minimum=1;uni.Maximum=63999;
  var apply=B("Apply and preview",30,250,290,blue);
  var reset=B("Forget bridge",345,250,200,ink);
  foreach(Control c in labels)settings.Controls.Add(c);
  settings.Controls.AddRange(new Control[]{local,sender,uni,addr,apply,reset,protocol,ips,same,tip});settings.BringToFront();
  if(!demo && File.Exists(path))try{
   var v=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser)).Split(new char[]{'|'});
   if(v[0]!=""){hue=new Bridge{ip=v[0],key=v[1],pin=v[2]};bridge.Text=hue.ip;}
   if(v.Length>=8){
    if(v.Length>=10)adapterId=v[9];
    savedGroup=v[3];if(v[4]!=""){local.Text=v[4];sender.Text=v[5];}
    protocol.SelectedIndex=v.Length>8&&v[8]=="sACN"?0:1;
    uni.Value=int.Parse(v[6]);addr.Value=int.Parse(v[7]);
   }
  }catch{Log("Settings read failed");help.Text="Saved setup unavailable. Pair the bridge again.";}
  options.Click+=(s,e)=>{settings.Visible=!settings.Visible;options.Text=settings.Visible?"Cancel":"Console settings";if(settings.Visible){protocol.SelectedIndex=activeSacn?0:1;local.Text=activeLocal;sender.Text=activeSender;uni.Value=activeU;addr.Value=activeA;}};
  apply.Click+=(s,e)=>{
   try{IP(local.Text);IP(sender.Text);}catch(Exception ex){MessageBox.Show(ex.Message);return;}
   settings.Hide();options.Text="Console settings";adapterId="";Listen();if(rx!=null)Save();
  };
  reset.Click+=(s,e)=>{
   if(MessageBox.Show("Forget the saved bridge on this PC?","HouseHue",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
   hue=null;connectionFailed=false;groups=null;savedGroup="";bridge.Clear();Save();settings.Hide();options.Text="Console settings";help.Text="Find your bridge and press its link button to pair again.";
  };
  bridge.TextChanged+=(s,e)=>{manual=false;connectionFailed=false;InvalidateHealth();group.Items.Clear();RefreshButtons();};
  group.SelectedIndexChanged+=(s,e)=>{manual=false;InvalidateHealth();if(group.SelectedIndex>=0){savedGroup=groups[group.Text];Save();}RefreshButtons();};
  find.Click+=(s,e)=>FindBridge();pair.Click+=(s,e)=>Connect();
  live.Click+=(s,e)=>{
   if(!Fresh()||rx.current==null)return;
   string warning=rx.current[0]==0||rx.current[6]>=128?"The current cue turns these lights OFF.":"The current cue will change these lights.";
   if(MessageBox.Show(group.Text+"\n"+warning+"\nStart live control?","HouseHue",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes||!Fresh())return;
   route=Bridge.Root+"grouped_light/"+groups[group.Text];rx.last=null;retry=DateTime.MinValue;manual=false;hadSignal=true;SetLive(true);Log("Live started");RefreshButtons();
  };
  stop.Click+=(s,e)=>{Log("Operator stopped live");SetLive(false);detail.Text="Live control stopped. The last command may finish. Use Hue for manual control.";RefreshButtons();};
  FormClosed+=(s,e)=>{if(rx!=null)rx.udp.Close();};
  delayed=startup;
  if(delayed)status.Text="Waiting 10 seconds for Windows networking…";
  Shown+=async (s,e)=>{if(delayed)await Task.Delay(10000);if(IsDisposed)return;delayed=false;Listen();if(hue!=null)Connect();};
  var timer=new Timer{Interval=40};timer.Tick+=(s,e)=>Tick();timer.Start();RefreshButtons();
 }
 string activeLocal,activeSender;
 int activeU,activeA;
 void Save(){
  if(demoMode)return;
  try{
   string data=String.Join("|",hue==null?"":hue.ip,hue==null?"":hue.key,hue==null?"":hue.pin,savedGroup,activeLocal,activeSender,activeU.ToString(),activeA.ToString(),ProtocolName,adapterId);
   Directory.CreateDirectory(Path.GetDirectoryName(path));
   File.WriteAllBytes(path+".tmp",ProtectedData.Protect(Encoding.UTF8.GetBytes(data),null,DataProtectionScope.CurrentUser));
   if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
  }catch{Log("Settings save failed");help.Text="Could not save settings. You may need to pair again next time.";}
 }
 void Listen(){
  if(rx!=null)rx.udp.Close();rx=null;
  activeLocal=local.Text;activeSender=sender.Text;activeU=(int)uni.Value;activeA=(int)addr.Value;activeSacn=protocol.SelectedIndex==0;
  portFault=true;
  try{var ips=Addresses();if(ips.ContainsKey(activeLocal))adapterId=ips[activeLocal];}catch{}
  Log("Listen "+ProtocolName+" universe="+activeU+" address="+activeA+" samePC="+(activeLocal==activeSender));
  int port=activeSacn?5568:6454;
  bool shared=false;
  try{shared=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(x=>x.Port==port&&(x.Address.Equals(IPAddress.Any)||x.Address.ToString()==activeLocal));}catch{}
  try{
   rx=new Receiver(IP(activeLocal),IP(activeSender),activeU,activeA,port,activeSacn);portFault=false;
   detail.Text=shared?"Another app is using UDP "+port+". Verify the signal or change protocol on both ends.":"Preview only. Select a group and check the incoming cue before starting.";
   if(shared)Log("Port already in use "+port);
  }
  catch(SocketException ex){Log("Input error "+Reason(ex));status.Text="Cannot start "+ProtocolName+" input";detail.Text=ex.SocketErrorCode==SocketError.AddressNotAvailable?"Choose the current PC address in Console settings.":"Check the PC address and port "+(activeSacn?5568:6454)+". Close duplicate copies, or change protocol on both ends.";}
  catch(Exception ex){Log("Input error "+Reason(ex));status.Text="Cannot receive MA3. Open Console settings.";detail.Text=ex.Message;}
  RefreshButtons();
 }
 bool Fresh(){return rx!=null && (DateTime.UtcNow-rx.seen).TotalSeconds<5;}
 void RefreshButtons(){
  bool idle=!delayed&&!busy&&!isLive&&!sending&&!overridePending;
  white.Enabled=!delayed&&!busy&&!overridePending&&group.SelectedIndex>=0;
  options.Enabled=bridge.Enabled=group.Enabled=pair.Enabled=find.Enabled=idle;
  live.Enabled=idle&&group.SelectedIndex>=0&&Fresh();stop.Enabled=isLive;
 }
 static string[] Discover(){
    var req=(HttpWebRequest)WebRequest.Create("https://discovery.meethue.com/");req.Timeout=req.ReadWriteTimeout=5000;
    using(var res=req.GetResponse())using(var input=new StreamReader(res.GetResponseStream())){
     var list=new JavaScriptSerializer().DeserializeObject(input.ReadToEnd()) as object[];
     return list.Cast<Map>().Select(x=>IP((string)x["internalipaddress"])).Where(x=>{
      var b=x.GetAddressBytes();return b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31;
     }).Select(x=>x.ToString()).Distinct().ToArray();
    }
 }
 // Reuse the saved TLS pin on every recovery candidate. Never register a new bridge here.
 static Bridge Recover(Bridge known){
  if(string.IsNullOrEmpty(known.pin)||string.IsNullOrEmpty(known.key))return null;
  foreach(string candidate in Discover().Where(x=>x!=known.ip).Take(3)){
   var h=new Bridge{ip=candidate,key=known.key,pin=known.pin};
   try{h.Call(Bridge.Root+"bridge");return h;}catch(WebException){}
  }
  return null;
 }
 async void FindBridge(){
  busy=true;RefreshButtons();help.Text="Looking for Hue bridges…";
  try{
   var ips=await Task.Run(()=>{
    return Discover();
   });
   if(ips.Length==1){bridge.Text=ips[0];help.Text="Bridge found. Press its round link button, then click Connect.";}
   else if(ips.Length>1)help.Text="Multiple bridges. Type the address from the Hue app. Found "+String.Join(", ",ips);
   else throw new Exception();
  }catch{Log("Discovery failed");help.Text="Discovery unavailable. Enter the bridge IP from the Hue app in the box above, press the bridge button and click Connect.";}
  finally{busy=false;RefreshButtons();}
 }
 static IPAddress IP(string s){
  IPAddress ip;if(!IPAddress.TryParse(s.Trim(),out ip)||ip.AddressFamily!=AddressFamily.InterNetwork||s.Split(new char[]{'.'}).Length!=4)throw new Exception("Enter a valid IPv4 address.");
  return ip;
 }
 async void Connect(){
  InvalidateHealth();busy=true;group.Items.Clear();RefreshButtons();help.Text="Connecting…";
  try{
   string ip=IP(bridge.Text).ToString();
   var h=hue!=null&&hue.ip==ip?hue:new Bridge{ip=ip};
   try{groups=await Task.Run(()=>{if(h.key==null)h.Pair();return h.Groups();});}
   catch(WebException){
    if(failures<1||h!=hue)throw;
    var moved=await Task.Run(()=>Recover(h));
    if(moved==null)throw;
    h=moved;
    groups=await Task.Run(()=>h.Groups());
    bridge.Text=h.ip;Log("Verified saved bridge at new address");
   }
   failures=0;connectionFailed=false;hue=h;Log("Bridge connected, groups="+groups.Count);help.Text="Connected. Choose your room or zone below.";
   foreach(string name in groups.Keys)group.Items.Add(name);
   foreach(var entry in groups)if(entry.Value==savedGroup){group.SelectedItem=entry.Key;help.Text="Connected. Your saved group is selected.";break;}
   Save();
  }catch(Exception ex){connectionFailed=true;nextPair=DateTime.UtcNow.AddSeconds(Math.Min(60,10*(++failures)));HealthText("Bridge connection failed");Log("Connect error "+Reason(ex));help.Text="Could not connect. "+ex.Message;}
  finally{busy=false;RefreshButtons();}
 }
 async void Tick(){
  if(delayed)return;
  Network();MonitorBridge();Indicate();

  var r=rx;if(r==null)return;
  try{r.Poll();if(signal!=Fresh()){signal=Fresh();if(signal){hadSignal=true;portFault=false;}Log("DMX signal="+signal+" frames="+r.frames);}}catch(Exception ex){Log("Receive error "+Reason(ex));SetLive(false);portFault=true;r.udp.Close();rx=null;status.Text="Check console settings";detail.Text=ex.Message;RefreshButtons();return;}
  if((r.ended||!Fresh())&&isLive){Log("Signal loss stopped live");SetLive(false);detail.Text="Signal lost. Last look held. When MA3 returns, start live control again.";}
  r.ended=false;RefreshButtons();
  if(!Fresh()){status.Text=manual?"Manual white   /   MA3 paused":"Preview   /   Waiting for MA3";meter.Text= "Send "+ProtocolName+" to "+activeLocal+"   •   Universe "+activeU+"   •   Address "+activeA;return;}
  status.Text=manual?"Manual white   /   MA3 paused":(isLive?"LIVE":"Preview")+ "   /   "+ProtocolName+" connected   /   "+(r.current[6]>=128?"Blackout":r.current[0]==0?"Lights off":"Dimmer "+Math.Round(r.current[0]*100/255.0)+"%");
  meter.Text="Red "+r.current[1]+"     Green "+r.current[2]+"     Blue "+r.current[3]+"     White "+r.current[4]+"     Fade "+(r.current[5]/10.0)+" s";
  if(!isLive||sending||!r.Due()||DateTime.UtcNow<retry)return;
  string body=r.target;Log("Send DMX "+String.Join(",",r.current));sending=true;r.next=DateTime.UtcNow.AddSeconds(1);
  try{await Task.Run(()=>hue.Call(route,body));r.last=body;Log("Bridge acknowledged");if(isLive)detail.Text="Bridge acknowledged   /   "+DateTime.Now.ToLongTimeString();}
  catch(Exception ex){Log("Send failed "+Reason(ex));if(overridePending)return;connectionFailed=true;InvalidateHealth();r.last=null;SetLive(false);detail.Text="Live stopped. Check the bridge. Verify Preview before restarting. "+Reason(ex);}
  finally{sending=false;RefreshButtons();}
 }
 static string phase="starting .NET";
 static void TraceStartup(string stage){
  phase=stage;
  try{
   var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hayden Productions");
   Directory.CreateDirectory(dir);
   File.AppendAllText(Path.Combine(dir,"HouseHue.log"),DateTime.UtcNow.ToString("o")+" v2.1.1 "+stage+Environment.NewLine);
  }catch{}
 }
 [STAThread] static int Main(string[] args){
  try{
   TraceStartup("Starting");
   return Run(args);
  }catch(Exception ex){
   Crash(ex);
   MessageBox.Show("HouseHue could not start while "+phase+".\n"+Reason(ex)+"\n\nPlease send HouseHue.log from %LOCALAPPDATA%\\Hayden Productions.","HouseHue startup",MessageBoxButtons.OK,MessageBoxIcon.Error);
   return 1;
  }
 }
 static int Run(string[] args){

  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  if(args.Contains("--test"))return Tests();
  AppDomain.CurrentDomain.UnhandledException+=(s,e)=>Crash(e.ExceptionObject as Exception);
  Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
  Application.EnableVisualStyles();
  bool demo=args.Contains("--ui-test");
  bool first;
  using(var gate=new System.Threading.Mutex(false,@"Local\HaydenProductions.HouseHue"+(demo?".test":""),out first))
  using(var wake=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\HaydenProductions.HouseHue.Show"+(demo?".test":""))){
  if(!first){TraceStartup("existing instance detected");if(!args.Contains("--startup"))wake.Set();return 0;}
  TraceStartup("creating the main window");
  var form=new PanelApp(demo,args.Contains("--startup"));
  form.Shown+=(s,e)=>TraceStartup("window created");
  var watch=new Timer{Interval=250};watch.Tick+=(s,e)=>{if(wake.WaitOne(0))form.Restore();};watch.Start();
  if(demo)form.Shown+=(s,e)=>{
   var timer=new Timer{Interval=1800};timer.Tick+=(a,b)=>{timer.Stop();Environment.ExitCode=form.rx!=null&&form.rx.frames>0?0:1;form.Close();};timer.Start();
  };
  Application.Run(form);watch.Dispose();return Environment.ExitCode;}
 }
 static int Tests(){
  var ipMap=new Dictionary<string,string>{{"192.168.1.20","A"},{"10.0.0.2","B"}};
  if(Replacement(ipMap,"192.168.1.10","A")!="192.168.1.20")return 12;
  ipMap.Add("192.168.1.21","A");
  if(Replacement(ipMap,"192.168.1.10","A")!="192.168.1.10")return 13;
  if(!WhiteCommand.Contains("333")||!WhiteCommand.Contains("100"))return 14;
  var sample=new object[]{
   new {id="group",type="grouped_light",owner=new {rid="zone"}},
   new {id="zone",type="zone",children=new[]{new {rid="l1"},new {rid="d2"},new {rid="d3"}}},
   new {id="l1",type="light",owner=new {rid="d1"}},new {id="l2",type="light",owner=new {rid="d2"}},
   new {id="l3",type="light",owner=new {rid="d3"}},new {id="l4",type="light",owner=new {rid="d4"}},
   new {type="zigbee_connectivity",owner=new {rid="d1"},status="connected"},
   new {type="zigbee_connectivity",owner=new {rid="d2"},status="disconnected"}};
  var data=(object[])new JavaScriptSerializer().DeserializeObject(Bridge.Json(sample));
  var summary=Bridge.Health(data,"group");
  if(!summary.Contains("3 lights")||!summary.Contains("1 offline")||!summary.Contains("1 unknown")||!Bridge.Health(data,"removed").Contains("missing"))return 11;
  var loop=IPAddress.Loopback;
  var r=new Receiver(loop,loop,0,1,0);
  using(r.udp)using(var tx=new UdpClient()){
   var p=new byte[26];Encoding.ASCII.GetBytes("Art-Net").CopyTo(p,0);
   p[9]=80;p[11]=14;p[17]=8;p[18]=128;p[22]=255;p[23]=50;
   var ep=(IPEndPoint)r.udp.Client.LocalEndPoint;
   Action send=()=>{tx.Send(p,p.Length,ep);System.Threading.Thread.Sleep(15);r.Poll();};
   p[14]=1;send();if(r.frames!=0)return 1;
   p[14]=0;send();if(!r.Due()||!r.target.Contains("5000")||!r.target.Contains("500"))return 2;
   r.last=r.target;send();if(r.Due())return 3;
   r.next=DateTime.UtcNow.AddSeconds(1);p[24]=128;send();
   if(!r.Due()||!r.target.Contains("false")||!r.target.Contains("\"duration\":0"))return 4;
   r.last=r.target;p[24]=127;p[19]=255;send();
   if(!r.target.Contains("xy")||!r.target.Contains("true"))return 5;
   p[18]=0;send();if(!r.target.Contains("false"))return 6;
  }
  var v=new Receiver(loop,loop,1,1,0,true);
  using(v.udp)using(var tx=new UdpClient()){
   var p=new byte[638];p[1]=16;Encoding.ASCII.GetBytes("ASC-E1.17").CopyTo(p,4);
   p[16]=114;p[17]=110;p[21]=4;p[38]=114;p[39]=88;p[43]=2;p[108]=100;
   p[114]=1;p[115]=114;p[116]=11;p[117]=2;p[118]=161;p[122]=1;p[123]=2;p[124]=1;p[126]=200;
   Action send=()=>{tx.Send(p,p.Length,(IPEndPoint)v.udp.Client.LocalEndPoint);System.Threading.Thread.Sleep(20);v.Poll();};
   p[112]=128;send();p[112]=0;p[114]=2;send();if(v.frames!=0)return 7;
   p[114]=1;send();if(!v.Due()||v.current[0]!=200)return 8;
   p[132]=255;send();if(!v.target.Contains("false"))return 9;
   p[112]=64;send();if(!v.ended||v.Due())return 10;
  }
  return 0;
 }
}
