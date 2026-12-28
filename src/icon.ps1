$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
public class Emblem {
 public static void Write(string path){
 int[] sizes={16,20,24,32,40,48,64,96,128,256};
 using(var output=new BinaryWriter(File.Create(path))){
 output.Write((short)0);output.Write((short)1);output.Write((short)sizes.Length);
 int offset=6+16*sizes.Length;
 foreach(int n in sizes){
 using(var bmp=new Bitmap(n,n))using(var g=Graphics.FromImage(bmp))using(var p=new GraphicsPath())using(var m=new MemoryStream()){
 g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/256f,n/256f);
 p.AddArc(3,3,110,110,180,90);p.AddArc(143,3,110,110,270,90);p.AddArc(143,143,110,110,0,90);p.AddArc(3,143,110,110,90,90);p.CloseFigure();
 using(var fill=new LinearGradientBrush(new Point(0,0),new Point(250,250),Color.FromArgb(109,66,88),Color.FromArgb(39,30,47)))g.FillPath(fill,p);
 using(var b=new SolidBrush(Color.FromArgb(242,154,186)))g.FillPolygon(b,new Point[]{new Point(32,179),new Point(89,71),new Point(131,71),new Point(75,179)});
 g.FillPolygon(Brushes.LavenderBlush,new Point[]{new Point(92,179),new Point(150,71),new Point(188,71),new Point(222,179),new Point(181,179),new Point(164,128),new Point(136,179)});
 using(var moon=new SolidBrush(Color.FromArgb(255,185,201))) g.FillEllipse(moon,68,45,34,34); bmp.Save(m,ImageFormat.Png);var data=m.ToArray();
 output.Write((byte)n);output.Write((byte)n);output.Write((short)0);output.Write((short)1);output.Write((short)32);output.Write(data.Length);output.Write(offset);
 long here=output.BaseStream.Position;output.BaseStream.Position=offset;output.Write(data);offset+=data.Length;output.BaseStream.Position=here;
 }}}}}
'@ -ReferencedAssemblies ([string[]]@('System.Drawing.Common','System.Drawing.Primitives','System.Drawing','System.Private.Windows.Core','System.Private.Windows.GdiPlus','System.ComponentModel.Primitives'))
[Emblem]::Write((Join-Path $PSScriptRoot "Mate.ico"))
