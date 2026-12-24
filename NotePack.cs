using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32;

class NotePack {
 const string Title="打包 Obsidian 笔记";
 const string Key=@"Software\Classes\SystemFileAssociations\.md\shell\ObsidianNotePack";
 static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ObsidianNotePack");
 static string Exe=Path.Combine(Home,"NotePack.exe");
 static StringComparer CI=StringComparer.OrdinalIgnoreCase;
 static void Setup(bool remove){
   if(remove){
     using(var k=Registry.CurrentUser.OpenSubKey(Key+@"\command"))
       if(k!=null && !CI.Equals(k.GetValue("") as string,"\""+Exe+"\" \"%1\"")) throw new Exception("菜单命令已变化，未删除。");
     Registry.CurrentUser.DeleteSubKeyTree(Key,false);
     if(!CI.Equals(Application.ExecutablePath,Exe) && File.Exists(Exe)) File.Delete(Exe);
     if(Directory.Exists(Home) && Directory.GetFileSystemEntries(Home).Length==0) Directory.Delete(Home);
     return;
   }
   Directory.CreateDirectory(Home);
   if(!CI.Equals(Application.ExecutablePath,Exe)) File.Copy(Application.ExecutablePath,Exe,true);
   using(var k=Registry.CurrentUser.CreateSubKey(Key)){
     k.SetValue("",Title+"（ZIP）");
     k.SetValue("MultiSelectModel","Single");
     using(var c=k.CreateSubKey("command")) c.SetValue("","\""+Exe+"\" \"%1\"");
   }
 }
 [STAThread] static int Main(string[] args){
   bool quiet=args.Length>0 && args[0]=="--quiet";
   try{
     string file=args.Length>(quiet?1:0)?args[quiet?1:0]:null;
     if(file=="--install" || file=="--remove"){
       Setup(file=="--remove");
       if(!quiet) MessageBox.Show(file=="--remove"?"已移除右键菜单。":"已安装。右键单篇 .md 文件，在“显示更多选项”中选择“打包 Obsidian 笔记（ZIP）”。",Title);
       return 0;
     }
     if(file==null){
       using(var d=new OpenFileDialog()){d.Filter="Markdown|*.md";d.Title="选择一篇笔记打包";if(d.ShowDialog()!=DialogResult.OK)return 0;file=d.FileName;}
     }
     var p=new NotePack();
     string zip=p.Pack(Path.GetFullPath(file));
     if(!quiet){
       if(p.errors.Count>0) MessageBox.Show("已生成 ZIP，但有 "+p.errors.Count+" 项未打包。原链接已保留，详见包内清单。\n\n"+String.Join("\n",p.errors.GetRange(0,Math.Min(5,p.errors.Count)))+"\n\n"+zip,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
       try{Process.Start("explorer.exe","/select,\""+zip+"\"");}catch{MessageBox.Show(zip,Title);}
     }
     return p.errors.Count==0?0:2;
   }catch(Exception e){if(!quiet)MessageBox.Show(e.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);else Console.Error.WriteLine(e.Message);return 1;}
 }
 string root,folder;
 Dictionary<string,string> files=new Dictionary<string,string>(CI);
 HashSet<string> names=new HashSet<string>(CI);
 List<string> errors=new List<string>();
 List<string> index;
 const string Img=@"\.(?:png|jpe?g|gif|bmp|svg|webp|avif|tiff?|ico|heic|heif|apng|jfif)$";
 bool Safe(string path){
   if(!path.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))return false;
   for(string s=path; !CI.Equals(s,root);s=Path.GetDirectoryName(s))
     if((File.GetAttributes(s)&FileAttributes.ReparsePoint)!=0)return false;
   return true;
 }
 void Scan(string dir){
   foreach(string f in Directory.EnumerateFiles(dir)) if(Regex.IsMatch(f,Img,RegexOptions.IgnoreCase))index.Add(f);
   foreach(string d in Directory.EnumerateDirectories(dir))
     if(!Path.GetFileName(d).StartsWith(".") && (File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)Scan(d);
 }
 string Resolve(string s,bool wiki){
   s=s.Replace('/','\\');
   if(s.Contains(":") || s.StartsWith(@"\\"))return null;
   bool absolute=s.StartsWith("\\");
   s=s.TrimStart('\\');
   string local=Path.GetFullPath(Path.Combine(folder,s)), vault=Path.GetFullPath(Path.Combine(root+"\\",s));
   bool rel=s.StartsWith(".\\")||s.StartsWith("..\\");
   foreach(string path in absolute?new[]{vault}:wiki&&!rel?new[]{vault,local}:new[]{local,vault})
     if(File.Exists(path)&&Safe(path))return path;
   if(absolute||rel)return null;
   if(index==null){index=new List<string>();if(Directory.Exists(Path.Combine(root,"assets")) && Safe(Path.Combine(root,"assets")))Scan(Path.Combine(root,"assets"));}
   if(index.Count==0 && !Directory.Exists(Path.Combine(root,"assets")) && Directory.Exists(Path.Combine(root,".obsidian")))Scan(root+"\\");
   string found=null;
   foreach(string path in index)if(path.EndsWith("\\"+s,StringComparison.OrdinalIgnoreCase)&&Safe(path)){
     if(found!=null)throw new Exception("有多张同名图片");
     found=path;
   }
   return found;
 }
 string CopyLink(string raw,bool wiki){
   string s=Regex.Replace(raw.Trim(),@"\\([() #])","$1");
   if(Regex.IsMatch(s,@"^(?:[a-z][a-z0-9+.-]*:|//)",RegexOptions.IgnoreCase))return null;
   string suffix="";
   if(!wiki){
     int i=s.IndexOfAny(new[]{'#','?'});
     if(i>=0){suffix=s.Substring(i);s=s.Substring(0,i);}
     s=Uri.UnescapeDataString(s);
   }
   if(!Regex.IsMatch(s,Img,RegexOptions.IgnoreCase))return null;
   try{
     string path=Resolve(s,wiki);
     if(path==null&&wiki&&s.Contains("%"))path=Resolve(Uri.UnescapeDataString(s),true);
     if(path==null)throw new Exception("找不到图片或路径不在库内");
     string name;
     if(!files.TryGetValue(path,out name)){
       name=Path.GetFileName(path);
       for(int n=2;!names.Add(name);n++)name=Path.GetFileNameWithoutExtension(path)+"-"+n+Path.GetExtension(path);
       files.Add(path,name);
     }
     return "./assets/"+Uri.EscapeDataString(name).Replace("(","%28").Replace(")","%29")+suffix;
   }catch(Exception e){string msg=e.Message+"  "+raw;if(!errors.Contains(msg))errors.Add(msg);return null;}
 }
 const string Pattern=@"(?<skip>^(?:[> ]*)?(?<f>`{3,}|~{3,})[^\n]*\n[\s\S]*?(?:^[> ]*\k<f>[ \t]*\r?$|\z)|<!--[\s\S]*?-->|(?<tick>`+)[^\r\n]*?\k<tick>)"
 +@"|(?<!\\)!\[\[(?<wiki>[^\]\r\n]+)\]\]"
 +@"|(?<!\\)!\[(?:\\.|[^\]\\\r\n])*\]\([ \t]*(?:<(?<url>[^>\r\n]+)>|(?<url>(?:\\.|\([^()\r\n]*\)|[^()\r\n\\])+?))(?:[ \t]+(?:""[^""\r\n]*""|'[^'\r\n]*'))?[ \t]*\)"
 +@"|<img\b[^>]*?\s+src\s*=\s*(?<q>['""])(?<url>[^'""]+)\k<q>[^>]*>"
 +@"|^ {0,3}\[(?<id>[^\]\r\n]+)\]:[ \t]*(?:<(?<url>[^>\r\n]+)>|(?<url>\S+))";
 string Rewrite(string input){
   return Regex.Replace(input,Pattern,delegate(Match m){
     if(m.Groups["skip"].Success)return m.Value;
     if(m.Groups["wiki"].Success){
       string[] parts=m.Groups["wiki"].Value.Split(new[]{"\\|","|"},StringSplitOptions.None);
       string url=CopyLink(parts[0],true);
       if(url==null)return m.Value;
       string alt=Path.GetFileNameWithoutExtension(parts[0]);
       if(parts.Length>1){
         string last=parts[parts.Length-1];
         bool sized=Regex.IsMatch(last,@"^\d+(x\d+)?$");
         if(!sized||parts.Length>2)alt=parts[1];
         if(sized)alt+=(m.Value.Contains(@"\|")?@"\|":"|")+last;
       }
       return "!["+alt.Replace("[","\\[").Replace("]","\\]")+"]("+url+")";
     }
     if(m.Groups["id"].Success){
       string id=Regex.Escape(m.Groups["id"].Value);
       if(!Regex.IsMatch(input,@"!\[(?:[^\]\r\n]*\]\[)?"+id+@"\]",RegexOptions.IgnoreCase))return m.Value;
     }
     Group g=m.Groups["url"];string link=CopyLink(g.Value,false);
     return link==null?m.Value:m.Value.Remove(g.Index-m.Index,g.Length).Insert(g.Index-m.Index,link);
   },RegexOptions.IgnoreCase|RegexOptions.Multiline,TimeSpan.FromSeconds(30));
 }
 static void Write(ZipArchive z,string name,string data){
   using(var w=new StreamWriter(z.CreateEntry(name).Open(),new UTF8Encoding(false)))w.Write(data);
 }
 string Pack(string file){
   if(!CI.Equals(Path.GetExtension(file),".md")||!File.Exists(file))throw new Exception("请选择一篇 .md 文件。");
   folder=Path.GetDirectoryName(file);
   string fallback=null;
   for(var d=new DirectoryInfo(folder);d!=null && d.Parent!=null;d=d.Parent){
     if(Directory.Exists(Path.Combine(d.FullName,".obsidian"))){root=d.FullName;break;}
     if(fallback==null&&Directory.Exists(Path.Combine(d.FullName,"assets")))fallback=d.FullName;
   }
   root=root??fallback??folder;
   string content=Rewrite(File.ReadAllText(file,new UTF8Encoding(false,true)));
   string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
   try{
     using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
     using(var z=new ZipArchive(stream,ZipArchiveMode.Create,false,Encoding.UTF8)){
       Write(z,Path.GetFileName(file),content);
       foreach(var f in files)z.CreateEntryFromFile(f.Key,"assets/"+f.Value,CompressionLevel.Fastest);
       if(errors.Count>0)Write(z,"未打包的图片.txt",String.Join("\r\n",errors));
     }
     string stem=Path.Combine(folder,Path.GetFileNameWithoutExtension(file));
     string dest=stem+".zip";
     for(int n=2;File.Exists(dest)||Directory.Exists(dest);n++)dest=stem+" ("+n+").zip";
     File.Move(temp,dest);return dest;
   }finally{if(File.Exists(temp))File.Delete(temp);}
 }
}

