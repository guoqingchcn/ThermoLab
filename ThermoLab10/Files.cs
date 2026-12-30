using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace RefpropQuery
{
    // XLSX is read as data. No macros or external links are evaluated.
    internal static class Files
    {
        const string Main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string Pkg="http://schemas.openxmlformats.org/package/2006/relationships";
        public static string SafeText(string v)
        {
            double d;
            return !Number.Try(v,out d) && v.TrimStart().Length>0 && "=+-@".Contains(v.TrimStart()[0]) ? "'"+v : v;
        }
        public static string Col(int index)
        {
            string result="";
            for (int i=index+1;i>0;i=(i-1)/26) result=(char)('A'+(i-1)%26)+result;
            return result;
        }
        static int Index(string address)
        {
            int n=0;
            foreach (var c in address.ToUpperInvariant().TakeWhile(c=>c>='A'&&c<='Z')) n=checked(n*26+c-'A'+1);
            return n-1;
        }
        public static List<string[]> Delimited(string text)
        {
            var list=new List<string[]>();
            var line=text.Split(new[]{'\n'},2)[0];
            using(var parser=new TextFieldParser(new StringReader(text)))
            {
                parser.SetDelimiters(line.Contains("\t")?"\t":line.Contains(";")&&!line.Contains(",")?";":",");
                parser.TrimWhiteSpace=false;
                while(!parser.EndOfData)
                {
                    var row=parser.ReadFields();
                    if(row!=null) list.Add(row);
                }
            }
            return list;
        }
        static XDocument Read(ZipArchive z,string name)
        {
            var entry=z.GetEntry(name);
            if(entry==null) throw new InvalidDataException("工作簿缺少 " + name);
            using(var stream=entry.Open())
            using(var xml=XmlReader.Create(stream,new XmlReaderSettings{XmlResolver=null,MaxCharactersInDocument=80000000}))
                return XDocument.Load(xml);
        }
        static Dictionary<string,string> Parts(ZipArchive z)
        {
            var wb=Read(z,"xl/workbook.xml");
            var rel=Read(z,"xl/_rels/workbook.xml.rels").Root.Elements()
                .Where(e=>((string)e.Attribute("Type")??"").EndsWith("/worksheet") && e.Attribute("TargetMode")==null)
                .ToDictionary(e=>(string)e.Attribute("Id"),e=>(string)e.Attribute("Target"));
            var sheets=new Dictionary<string,string>();
            foreach(var part in wb.Descendants().Where(e=>e.Name.LocalName=="sheet"))
            {
                var id=part.Attributes().First(a=>a.Name.LocalName=="id").Value;
                if(rel.ContainsKey(id)) sheets.Add((string)part.Attribute("name"),
                    new Uri(new Uri("https://local.invalid/xl/workbook.xml"),rel[id]).AbsolutePath.TrimStart('/'));
            }
            return sheets;
        }
        public static string[] Sheets(string path)
        {
            using(var zip=ZipFile.OpenRead(path)) return Parts(zip).Keys.ToArray();
        }
        static string Rich(XElement node)
        {
            return string.Concat(node.Descendants().Where(t=>t.Name.LocalName=="t" && t.Parent.Name.LocalName!="rPh").Select(t=>t.Value));
        }
        public static List<string[]> Import(string path,string tab)
        {
            if(!path.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase))
            {
                try { return Delimited(File.ReadAllText(path,new UTF8Encoding(false,true))); }
                catch(DecoderFallbackException) { return Delimited(File.ReadAllText(path,Encoding.GetEncoding(936))); }
            }
            using(var z=ZipFile.OpenRead(path))
            {
                var parts=Parts(z);
                var doc=Read(z,parts[tab??parts.Keys.First()]);
                XNamespace ns=doc.Root.Name.Namespace;
                string[] shared=z.GetEntry("xl/sharedStrings.xml")==null ? new string[0] :
                    Read(z,"xl/sharedStrings.xml").Root.Elements().Where(e=>e.Name.LocalName=="si").Select(Rich).ToArray();
                var rows=new List<string[]>();
                foreach(var row in doc.Root.Element(ns+"sheetData").Elements(ns+"row"))
                {
                    var values=new List<string>();
                    foreach(var cell in row.Elements(ns+"c"))
                    {
                        string type=(string)cell.Attribute("t");
                        int index=cell.Attribute("r")==null ? values.Count : Index((string)cell.Attribute("r"));
                        string value=(string)cell.Element(ns+"v")??"";
                        if(type=="inlineStr") value=Rich(cell);
                        if(type=="s" && value!="") value=shared[int.Parse(value,Number.Inv)];
                        if(type=="b") value=value=="1"?"TRUE":"FALSE";
                        if(value=="" && cell.Element(ns+"f")!=null) value="#无公式缓存";
                        if(value=="") continue;
                        if(index<0 || index>=16384) throw new InvalidDataException("工作表列地址无效。");
                        while(values.Count<=index) values.Add("");
                        values[index]=value;
                    }
                    if(values.Count!=0) rows.Add(values.ToArray());
                }
                return rows;
            }
        }

        internal static void Part(ZipArchive zip,string name,string content)
        {
            using(var writer=new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) writer.Write(content);
        }
        static void Xlsx(Stream stream,Sheet sheet)
        {
            ReportExporter.Workbook(stream,new[]{new KeyValuePair<string,Sheet>("物性数据",sheet)});
        }
        internal static void Styles(ZipArchive zip)
        {
                Part(zip,"xl/styles.xml","<styleSheet xmlns='"+Main+@"'>
<fonts count='2'><font><sz val='11'/><name val='Calibri'/></font><font><b/><color rgb='FFFFFFFF'/><sz val='11'/><name val='Calibri'/></font></fonts>
<fills count='3'><fill><patternFill patternType='none'/></fill><fill><patternFill patternType='gray125'/></fill><fill><patternFill patternType='solid'><fgColor rgb='FF126860'/><bgColor indexed='64'/></patternFill></fill></fills>
<borders count='1'><border/></borders><cellStyleXfs count='1'><xf numFmtId='0' fontId='0' fillId='0' borderId='0'/></cellStyleXfs>
<cellXfs count='3'><xf numFmtId='0' fontId='0' fillId='0' borderId='0' xfId='0'/><xf numFmtId='0' fontId='1' fillId='2' borderId='0' xfId='0' applyFill='1' applyFont='1' applyAlignment='1'><alignment wrapText='1' vertical='center'/></xf><xf numFmtId='0' fontId='0' fillId='0' borderId='0' xfId='0' applyAlignment='1'><alignment wrapText='1' vertical='top'/></xf></cellXfs>
<cellStyles count='1'><cellStyle name='Normal' xfId='0' builtinId='0'/></cellStyles></styleSheet>");
        }
        internal static void Worksheet(ZipArchive zip,string file,Sheet sheet,bool gallery=false)
        {
            if(sheet.Header.Length==0||sheet.Header.Length>16384||sheet.Rows.Count>=1048576)
                throw new InvalidOperationException("数据量超过 Excel 工作表容量或缺少表头。");
                using(var output=zip.CreateEntry(file).Open())
                using(var x=XmlWriter.Create(output,new XmlWriterSettings{Encoding=new UTF8Encoding(false)}))
                {
                    x.WriteStartElement("worksheet",Main);
                    x.WriteRaw("<sheetViews><sheetView workbookViewId='0'><pane ySplit='1' topLeftCell='A2' activePane='bottomLeft' state='frozen'/></sheetView></sheetViews><cols>");
                    for(int j=0;j<sheet.Header.Length;j++)
                    {
                        int width=sheet.Rows.Take(1024).Where(row=>j<row.Length).Select(row=>sheet.Display(j,row[j]))
                            .Concat(new[]{sheet.Heading(j)}).Max(v=>v.Sum(c=>c>127?2:1));
                        int w=Math.Min(65,Math.Max(13,width+4));
                        x.WriteRaw(string.Format(Number.Inv,"<col min='{0}' max='{0}' width='{1}' customWidth='1'/>",j+1,w));
                    }
                    x.WriteRaw("</cols>");
                    x.WriteStartElement("sheetData",Main);
                    int n=0;
                    foreach(object[] row in new[]{(object[])sheet.Header}.Concat(sheet.Rows))
                    {
                        n++;
                        x.WriteStartElement("row",Main);
                        x.WriteAttributeString("r",n.ToString(Number.Inv));
                        for(int j=0;j<row.Length;j++)
                        {
                            string v=row[j] is double&&Number.Valid((double)row[j])?((double)row[j]).ToString("R",Number.Inv):sheet.Display(j,row[j],n==1);
                            if(v=="") continue;
                            if(v.Length>32767) throw new InvalidDataException("第 "+n+" 行单元格文本过长。");
                            x.WriteStartElement("c",Main);
                            x.WriteAttributeString("r",Col(j)+n.ToString(Number.Inv));
                            if(n==1) x.WriteAttributeString("s","1");
                        else if(row[j] is string&&(v.Length>56||v.IndexOf('\n')>=0||v.Sum(c=>c>127?2:1)>60))
                            x.WriteAttributeString("s","2");
                            if(row[j] is int || (row[j] is double && Number.Valid((double)row[j])))
                                x.WriteElementString("v",Main,v);
                            else
                            {
                                x.WriteAttributeString("t","inlineStr");
                                x.WriteStartElement("is",Main);
                                x.WriteStartElement("t",Main);
                                x.WriteAttributeString("xml","space",null,"preserve");
                                x.WriteString(v);
                                x.WriteEndElement(); x.WriteEndElement();
                            }
                            x.WriteEndElement();
                        }
                        x.WriteEndElement();
                    }
                    x.WriteEndElement();
                    x.WriteRaw("<autoFilter ref='A1:"+Col(sheet.Header.Length-1)+n.ToString(Number.Inv)+"'/>");
                    if(gallery)x.WriteRaw("<drawing xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships' r:id='rId1'/>");
                    x.WriteEndElement();
                }
            }
        
        public static void Export(string path,Sheet sheet)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var file=File.Create(temp))
                {
                    if(path.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)) Xlsx(file,sheet);
                    else using(var text=new StreamWriter(file,new UTF8Encoding(true))){
                        bool heading=true;
                        foreach(object[] row in new[]{(object[])sheet.Header}.Concat(sheet.Rows)){
                            text.WriteLine(string.Join(",",row.Select((v,j)=>"\""+SafeText(sheet.Display(j,v,heading)).Replace("\"","\"\"")+"\"")));
                            heading=false;
                        }
                    }
                }
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
}


