using System;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            System.Threading.Thread.CurrentThread.CurrentCulture=Number.Inv;
            if(args.Length>0 && string.Equals(args[0],"/worker",StringComparison.OrdinalIgnoreCase))
                return ParallelWorkerPool.Worker();
            if(args.Length>0 && string.Equals(args[0],"/cli",StringComparison.OrdinalIgnoreCase))
                return ProjectCli.Run(args);
            if (args.Length == 1 && string.Equals(args[0], "/test", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var point = RefpropNative.Query("WATER.FLD", "TP", 300, 101.325);
                    Console.WriteLine("WATER 300 K 101.325 kPa  {0} kg/m3", StatePoint.Format(point.D));
                    if(Math.Abs(point.D - 996.56)>=.05)return 1;
                    Console.WriteLine("PASS");
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                var form=new QueryForm();
                Application.Run(form);
                return 0;
            }
            catch (Exception e)
            {
                Locale.Message(null,e.Message + Environment.NewLine + "请检查计算库和数据目录 " + RefpropNative.Root,
                    "ThermoLab 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
