using System.Drawing;
using System.Windows.Forms;
partial class Studio{
 sealed class DuskColors:ProfessionalColorTable{
 static readonly Color shell=Color.FromArgb(39,39,45),selection=Color.FromArgb(82,58,72),border=Color.FromArgb(71,68,78);
 public override Color ToolStripDropDownBackground{get{return shell;}}
 public override Color MenuBorder{get{return border;}}
 public override Color MenuItemBorder{get{return selection;}}
 public override Color MenuItemSelected{get{return selection;}}
 public override Color MenuItemSelectedGradientBegin{get{return selection;}}
 public override Color MenuItemSelectedGradientEnd{get{return selection;}}
 public override Color SeparatorDark{get{return border;}}
 public override Color SeparatorLight{get{return shell;}}
 }
 void PaintMenu(){
 trayMenu.Renderer=new ToolStripProfessionalRenderer(new DuskColors()){RoundedEdges=false};
 trayMenu.BackColor=Color.FromArgb(39,39,45);
 trayMenu.Padding=new Padding(5);
 foreach(ToolStripItem item in trayMenu.Items){
 if(item is ToolStripSeparator)continue;
 item.ForeColor=Color.FromArgb(250,241,246);
 item.Padding=new Padding(12,7,14,7);}
 trayMenu.Items[0].ForeColor=Color.FromArgb(248,179,201);}
}