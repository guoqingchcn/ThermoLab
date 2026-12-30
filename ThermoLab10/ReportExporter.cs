using System;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Collections.Generic;
using System.Windows.Forms;
using Tab=System.Collections.Generic.KeyValuePair<string,RefpropQuery.Sheet>;
using Chart=System.Collections.Generic.KeyValuePair<string,System.Drawing.Bitmap>;

namespace RefpropQuery
{
    internal static class ReportExporter
    {
        internal static void Atomic(string path,Action<Stream> write){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var stream=File.Create(tmp))write(stream);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static string Clean(string title,HashSet<string> names){
            string s=new string((title??"").Where(c=>!char.IsControl(c)&&!"[]:*?/\\".Contains(c)).ToArray()).Trim().Trim('\'');
            if(s.Length==0)s="Sheet";
            for(int i=1;;i++){
                string suffix=i==1?"":"_"+i.ToString(Number.Inv);
                int length=Math.Min(s.Length,31-suffix.Length);
                if(char.IsHighSurrogate(s[length-1]))length--;
                string name=s.Substring(0,length).TrimEnd(' ','\'')+suffix;
                if(name.Length>0&&names.Add(name))return name;
            }
        }
        public static void ExportWorkbook(string path,IList<Tab> sheets){
            Atomic(path,stream=>Workbook(stream,sheets));
        }
        public static void ExportWorkbook(string path,IList<Tab> sheets,IList<Chart> charts){
            if(charts==null||charts.Count==0){ExportWorkbook(path,sheets);return;}
            var tabs=sheets.ToList();
            var index=new Sheet("图表目录");
            foreach(var item in charts)index.Add(item.Key);
            tabs.Add(new Tab("图表",index));
            Atomic(path,stream=>Workbook(stream,tabs,charts));
        }
        static void Gallery(ZipArchive zip,IList<Chart> charts,string file,StringBuilder types){
            const string pkg="http://schemas.openxmlformats.org/package/2006/relationships";
            const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            const string drawing="http://schemas.openxmlformats.org/drawingml/2006/";
            types.Append("<Default Extension='png' ContentType='image/png'/><Override PartName='/xl/drawings/drawing1.xml' ContentType='application/vnd.openxmlformats-officedocument.drawing+xml'/>");
            Files.Part(zip,"xl/worksheets/_rels/"+Path.GetFileName(file)+".rels",
                "<Relationships xmlns='"+pkg+"'><Relationship Id='rId1' Type='"+rel+"/drawing' Target='../drawings/drawing1.xml'/></Relationships>");
            var doc=new StringBuilder("<xdr:wsDr xmlns:xdr='"+drawing+"spreadsheetDrawing' xmlns:a='"+drawing+"main' xmlns:r='"+rel+"'>");
            var links=new StringBuilder("<Relationships xmlns='"+pkg+"'>");
            for(int i=0;i<charts.Count;i++){
                string id=(i+1).ToString(Number.Inv);
                using(var stream=zip.CreateEntry("xl/media/plot"+id+".png").Open())
                    charts[i].Value.Save(stream,ImageFormat.Png);
                links.Append("<Relationship Id='rId"+id+"' Type='"+rel+"/image' Target='../media/plot"+id+".png'/>");
                doc.Append("<xdr:oneCellAnchor><xdr:from><xdr:col>2</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>"+
                    (2+31*i).ToString(Number.Inv)+"</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>"+
                    "<xdr:ext cx='9048750' cy='5067300'/><xdr:pic><xdr:nvPicPr><xdr:cNvPr id='"+id+"' name='Plot "+id+
                    "'/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip r:embed='rId"+id+
                    "'/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:prstGeom prst='rect'><a:avLst/>"+
                    "</a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor>");
            }
            Files.Part(zip,"xl/drawings/drawing1.xml",doc.Append("</xdr:wsDr>").ToString());
            Files.Part(zip,"xl/drawings/_rels/drawing1.xml.rels",links.Append("</Relationships>").ToString());
        }
        internal static void Workbook(Stream stream,IList<Tab> sheets,IList<Chart> charts=null){
            if(sheets==null||sheets.Count==0)throw new ArgumentException("工作簿至少需要一张表。");
            const string main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            const string pkg="http://schemas.openxmlformats.org/package/2006/relationships";
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
                var types=new StringBuilder("<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Default Extension='xml' ContentType='application/xml'/><Override PartName='/xl/workbook.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml'/><Override PartName='/xl/styles.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml'/>");
                var book=new StringBuilder("<workbook xmlns='"+main+"' xmlns:r='"+rel+"'><sheets>");
                var links=new StringBuilder("<Relationships xmlns='"+pkg+"'><Relationship Id='styles' Type='"+rel+"/styles' Target='styles.xml'/>");
                var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"History"};
                for(int i=0;i<sheets.Count;i++){
                    string id=(i+1).ToString(Number.Inv);
                    string file="worksheets/sheet"+id+".xml";
                    string name=System.Security.SecurityElement.Escape(Clean(Locale.T(sheets[i].Key),used));
                    types.Append("<Override PartName='/xl/"+file+"' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml'/>");
                    book.Append("<sheet name='"+name+"' sheetId='"+id+"' r:id='rId"+id+"'/>");
                    links.Append("<Relationship Id='rId"+id+"' Type='"+rel+"/worksheet' Target='"+file+"'/>");
                    bool gallery=charts!=null&&i==sheets.Count-1;
                    Files.Worksheet(zip,"xl/"+file,sheets[i].Value,gallery);
                    if(gallery)Gallery(zip,charts,file,types);
                }
                Files.Part(zip,"[Content_Types].xml",types.Append("</Types>").ToString());
                Files.Part(zip,"_rels/.rels","<Relationships xmlns='"+pkg+"'><Relationship Id='rId1' Type='"+rel+"/officeDocument' Target='xl/workbook.xml'/></Relationships>");
                Files.Part(zip,"xl/workbook.xml",book.Append("</sheets></workbook>").ToString());
                Files.Part(zip,"xl/_rels/workbook.xml.rels",links.Append("</Relationships>").ToString());
                Files.Styles(zip);
            }
        }
        internal static List<Tab> CycleSheets(CycleResult v,Fluid f,Sheet scan){
            var summary=new Sheet("类别","项目","数值 / 工质","补充参数","说明","温度 °C");
            summary.Add("性能","制冷 COP",v.COP,"制热 COP",v.HP);
            summary.Add("负荷","制冷量 kW",v.Cold,"输入功率 kW",v.Total);
            foreach(var row in CycleReport.Full(v,f,null).Rows.TakeWhile(a=>(string)a[0]!="性能"))summary.Add(row);
            var rows=CycleReport.States(v,true);
            rows.Rows.RemoveAll(a=>!Number.Valid((double)a[9]));
            var tabs=new List<Tab>{new Tab("1_工况与概览",summary),new Tab("2_部件性能",CycleReport.Performance(v)),
                new Tab("3_关键状态点",CycleReport.States(v,false)),new Tab("4_沿程换热分段",rows)};
            if(scan!=null)tabs.Add(new Tab("5_变工况扫描",scan));
            return tabs;
        }
        internal static void CyclePdf(string path,CycleResult v,IList<Tab> tabs){
            var charts=new List<Chart>();
            try{
                using(var c=new Circuit{Width=900,Height=460,Result=v})
                using(var p=new Plot{Width=900,Height=460,Dots=false,TypeSize=14}){
                    for(int i=0;i<5;i++){
                        if(i==1||i==2)CycleReport.Diagram(p,v,i+2);
                        if(i>=3)CycleReport.Temperature(p,v,i==3);
                        var image=new Bitmap(1800,920);
                        charts.Add(new Chart(i==0?"循环流程图":p.Caption,image));
                        using(var g=Graphics.FromImage(image)){
                            g.Clear(Color.White);g.ScaleTransform(2,2);
                            if(i==0)c.Render(g);else p.Render(g,null);
                        }
                    }
                }
                ExportPdfReport(path,v.Spec.Code+"   制冷循环工程计算书",tabs[0].Value,charts,tabs.Skip(1).ToList());
            }finally{foreach(var chart in charts)chart.Value.Dispose();}
        }

        // Write pages as they are rendered, retaining only the cross-reference
        // offsets and page IDs. All lengths and offsets count bytes.
        sealed class Pdf
        {
            readonly Stream file;
            readonly List<long> offsets=new List<long>();
            readonly List<string> kids=new List<string>();
            void Write(string s){var a=Encoding.ASCII.GetBytes(s);file.Write(a,0,a.Length);}
            static string N(long i){return i.ToString(Number.Inv);}
            void Object(int id,string body){
                while(offsets.Count<id)offsets.Add(0);
                offsets[id-1]=file.Position;
                Write(N(id)+" 0 obj\n"+body);
            }
            public Pdf(Stream f){
                file=f;Write("%PDF-1.4\n");Object(1,"<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            }
            public void Page(Bitmap page,string caption){
                // Attach a Unicode page description to the rendered table or chart.
                string description=BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(caption)).Replace("-","");
                int id=3+kids.Count*3;
                kids.Add(N(id)+" 0 R");
                string size=page.Width>page.Height?"842 595":"595 842";
                Object(id,"<< /Type /Page /ThermoLabCaption <FEFF"+description+"> /Parent 2 0 R /MediaBox [0 0 "+size+"] /Resources << /XObject << /Im "+N(id+1)+" 0 R >> >> /Contents "+N(id+2)+" 0 R >>\nendobj\n");
                using(var jpeg=new MemoryStream()){
                    using(var args=new EncoderParameters(1)){
                        args.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,94L);
                        page.Save(jpeg,ImageCodecInfo.GetImageEncoders().First(c=>c.MimeType=="image/jpeg"),args);
                    }
                    Object(id+1,"<< /Type /XObject /Subtype /Image /Width "+N(page.Width)+" /Height "+N(page.Height)+
                        " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "+N(jpeg.Length)+" >>\nstream\n");
                    jpeg.WriteTo(file);Write("\nendstream\nendobj\n");
                }
                string data="q\n"+size.Replace(" "," 0 0 ")+" 0 0 cm\n/Im Do\nQ\n";
                Object(id+2,"<< /Length "+N(data.Length)+" >>\nstream\n"+data+"endstream\nendobj\n");
            }
            public void Finish(){
                Object(2,"<< /Type /Pages /Count "+N(kids.Count)+" /Kids ["+string.Join(" ",kids)+"] >>\nendobj\n");
                long start=file.Position;
                Write("xref\n0 "+N(offsets.Count+1)+"\n0000000000 65535 f \n");
                foreach(long n in offsets)Write(n.ToString("D10",Number.Inv)+" 00000 n \n");
                Write("trailer\n<< /Size "+N(offsets.Count+1)+" /Root 1 0 R >>\nstartxref\n"+N(start)+"\n%%EOF\n");
            }
        }
        // Give each column enough space for its longest word before distributing
        // the remaining space to descriptions. Reuse the widths on subsequent pages.
        static float[] ColumnWidths(Graphics g,Font font,Sheet sheet,int[] keys,float total){
            var minimum=new float[keys.Length];
            var desired=new float[keys.Length];
            for(int i=0;i<keys.Length;i++){
                int k=keys[i];
                var labels=new[]{sheet.Heading(k)}.Concat(sheet.Rows.Take(200)
                    .Where(row=>row.Length>k).Select(row=>Cell(sheet,k,row[k]))).Distinct();
                minimum[i]=76;
                foreach(string s in labels){
                    float width=g.MeasureString(s,font).Width+24;
                    desired[i]=Math.Max(desired[i],Math.Min(520,width));
                    // Keep compact units and short labels (e.g. "Evap. inlet °C") on one line.
                    if(width<=205)minimum[i]=Math.Max(minimum[i],width+6);
                    if(width<=minimum[i])continue;
                    foreach(string word in s.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                        minimum[i]=Math.Max(minimum[i],Math.Min(340,g.MeasureString(word,font).Width+25));
                }
                desired[i]=Math.Max(18,desired[i]-minimum[i]);
            }
            float used=minimum.Sum(),extra=desired.Sum();
            return minimum.Select((v,i)=>used>=total?total*v/used:v+(total-used)*desired[i]/extra).ToArray();
        }
        static string Cell(Sheet sheet,int column,object v){
            return v is double?Number.Show((double)v,8):sheet.Display(column,v);
        }
        public static void ExportPdfReport(string path,string title,Sheet summary,IList<Chart> charts,IList<Tab> tables){
            Atomic(path,stream=>{
                var pdf=new Pdf(stream);
                using(var big=new Font("Microsoft YaHei UI",37,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var head=new Font("Microsoft YaHei UI",27,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var font=new Font("Microsoft YaHei UI",22,GraphicsUnit.Pixel))
                using(var ink=new SolidBrush(Ui.Ink))
                using(var teal=new SolidBrush(Color.FromArgb(18,104,96)))
                using(var pale=new SolidBrush(Ui.Pale))
                using(var rule=new Pen(Color.FromArgb(198,215,219),1)){
                    int no=0;
                    string pageHeader="";
                    Action<string,bool,Action<Graphics,int,int>> page=(name,wide,draw)=>{
                        int w=wide?2105:1488,h=wide?1488:2105;
                        using(var img=new Bitmap(w,h,PixelFormat.Format24bppRgb))
                        using(var g=Graphics.FromImage(img)){
                            img.SetResolution(180,180);
                            g.Clear(Color.White);
                            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                            g.FillRectangle(teal,72,60,9,52);
                            g.DrawString(Locale.T(title),big,ink,102,58);
                            name=Locale.T(name);
                        g.DrawString(name,head,teal,72,141);
                            g.DrawLine(rule,72,h-96,w-72,h-96);
                            g.DrawString(Locale.T("ThermoLab    /    REFPROP     ·     工程计算书"),font,teal,72,h-78);
                            g.DrawString((++no).ToString("D2",Number.Inv),font,ink,w-145,h-78);
                            draw(g,w,h);g.Flush();pdf.Page(img,name+" "+pageHeader);pageHeader="";
                        }
                    };
                    Action<string,Sheet> table=(label,sheet)=>{
                        int cols=sheet.Header.Length;
                        if(cols==0)throw new ArgumentException("缺少表头。");
                        // Wide scans retain the first column on every horizontal slice.
                        for(int col=1;col<Math.Max(cols,2);col+=9){
                            int[] keys=new[]{0}.Concat(Enumerable.Range(col,Math.Min(9,cols-col))).ToArray();
                            int index=0;
                        float[] widths=null;
                        do{
                                page(label+(cols>10?"    ·    列 "+Files.Col(col)+" – "+Files.Col(keys.Last()):""),keys.Length>6,(g,w,h)=>{
                                    float y=205;
                                    bool cards=sheet==summary&&index==0&&col==1&&sheet.Rows.Count>=2&&sheet.Rows[0].Length>=5&&
                                        sheet.Rows[1].Length>=5&&Sheet.Str(sheet.Rows[0][1])=="制冷 COP";
                                    if(cards){
                                        float slot=(w-144)/4f;
                                        for(int k=0;k<4;k++){
                                            var row=sheet.Rows[k/2];
                                            float left=72+k*slot;
                                            g.FillRectangle(pale,left,y,slot-10,132);
                                            g.DrawString(Cell(sheet,1+k%2*2,row[1+k%2*2]),font,teal,left+16,y+14);
                                            g.DrawString(Cell(sheet,2+k%2*2,row[2+k%2*2]),big,ink,left+16,y+53);
                                        }
                                        y+=166;
                                    }
                                    int startRow=index;
                                    pageHeader=string.Join(" | ",keys.Select(sheet.Heading));
                                    if(widths==null)widths=ColumnWidths(g,font,sheet,keys,w-144);
                                    for(int j=-1;j<sheet.Rows.Count;j=index){
                                        bool header=j<0;
                                        object[] row=header?sheet.Header:sheet.Rows[j];
                                        string[] cells=keys.Select(k=>header?sheet.Heading(k):k<row.Length?Cell(sheet,k,row[k]):"").ToArray();
                                        float rowHeight=52;
                                        for(int k=0;k<cells.Length;k++)rowHeight=Math.Max(rowHeight,18+g.MeasureString(cells[k],font,(int)widths[k]-21).Height);
                                        if(y+rowHeight>h-118){
                                            if(header||index==startRow)throw new InvalidDataException("单行过高，无法排版 "+label);
                                            break;
                                        }
                                        float x=72;
                                        g.FillRectangle(header?teal:j%2==0?pale:Brushes.White,x,y,w-144,rowHeight);
                                        for(int k=0;k<cells.Length;k++){
                                            g.DrawRectangle(rule,x,y,widths[k],rowHeight);
                                            g.DrawString(cells[k],font,header?Brushes.White:ink,new RectangleF(x+9,y+8,widths[k]-18,rowHeight-10));
                                            x+=widths[k];
                                        }
                                        y+=rowHeight;if(!header)index++;
                                    }
                                });
                            }while(index<sheet.Rows.Count);
                        }
                    };
                    if(summary!=null)table("01    工况与概览",summary);
                    if(charts!=null)foreach(var chart in charts)page(chart.Key,true,(g,w,h)=>{
                        var img=chart.Value;
                        double scale=Math.Min((w-144.0)/img.Width,(h-342.0)/img.Height);
                        int x=(int)(img.Width*scale),y=(int)(img.Height*scale);
                        g.DrawImage(img,(w-x)/2,(h-y)/2+40,x,y);
                    });
                    if(tables!=null)foreach(var t in tables)table(t.Key,t.Value);
                    if(no==0)throw new ArgumentException("没有报告内容。");
                    pdf.Finish();
                }
            });
        }
    }
}

