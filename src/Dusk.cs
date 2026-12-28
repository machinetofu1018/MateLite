using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;

partial class Studio{
 // Static WPF drawing. The scene is shared by all sizes and clipped at the panel edge.
 static DrawingImage Dusk(){
 var d=new DrawingGroup();var rng=new Random(734);
 using(var c=d.Open()){
 c.PushClip(new RectangleGeometry(new Rect(0,0,690,147)));
 c.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,690,147));
 var haze=new RadialGradientBrush();
 haze.GradientStops.Add(new GradientStop(Color.FromArgb(230,245,143,153),0));
 haze.GradientStops.Add(new GradientStop(Color.FromArgb(160,185,97,128),.35));
 haze.GradientStops.Add(new GradientStop(Color.FromArgb(110,109,68,95),.68));
 haze.GradientStops.Add(new GradientStop(Color.FromArgb(0,89,58,87),1));
 c.DrawEllipse(haze,null,new Point(475,100),455,180);
 for(int i=0;i<64;i++){
 double x=rng.Next(160,690),y=rng.Next(5,82),r=.28+.65*rng.NextDouble();
 c.DrawEllipse(C("#8DFFF3E7"),null,new Point(x,y),r,r);}
 Point sun=new Point(490,73);
 c.DrawEllipse(C("#10FFDAE2"),null,sun,64,64);
 c.DrawEllipse(C("#15FFC6CB"),null,sun,52,52);
 c.DrawEllipse(Gradient("#FFE4CA","#F58DAD",90),null,sun,41,41);
 for(int i=0;i<15;i++){
 double x=rng.Next(255,682),y=rng.Next(45,89);
 c.DrawEllipse(C("#30FDC2C6"),null,new Point(x,y),rng.Next(12,68),.48);}
 string[] ridges={
 "M 0,122 L 65,108 116,115 187,83 220,90 254,76 267,78 321,54 372,87 395,78 407,80 455,63 468,68 487,80 528,71 552,61 576,66 612,39 637,57 675,41 700,42 700,158 0,158 Z",
 "M 0,115 L 113,87 161,93 186,88 232,107 284,93 320,86 349,90 385,66 397,71 434,91 478,100 518,86 558,74 588,78 631,55 650,58 703,28 703,155 0,155 Z",
 "M 0,134 L 120,122 208,104 254,123 310,106 359,98 386,106 425,93 451,98 472,105 529,97 566,84 591,86 652,60 700,69 700,160 0,160 Z",
 "M 0,141 L 135,122 195,119 249,125 265,121 287,116 338,104 395,119 452,126 502,117 544,111 588,91 633,95 660,86 699,80 699,160 0,160 Z",
 "M 0,150 L 85,139 130,140 211,128 247,129 305,133 365,125 451,139 506,136 576,124 625,103 698,85 698,155 0,155 Z"};
 string[] top={"#BA788D","#915B78","#67455F","#483447","#292634"};
 string[] bottom={"#F0A6A4","#C18798","#A16D83","#755065","#47384C"};
 for(int k=0;k<ridges.Length;k++){
 var geometry=Geometry.Parse(ridges[k]);var paint=Gradient(top[k],bottom[k],90);
 c.DrawGeometry(paint,null,geometry);
 if(k>=3){
 for(int i=0;i<175;i++){
 double x=rng.Next(510,700);double y=(k==3?131:151)-(x-510)*.285+rng.Next(0,6);
 double h=(k==3?2:4)+rng.NextDouble()*(k==3?9:16);
 for(int a=0;a<3;a++){
 var tri=new StreamGeometry();using(var ctx=tri.Open()){
 double baseY=y-h*.23*a;double width=h*(.21-.03*a);
 ctx.BeginFigure(new Point(x-width,baseY),true,true);
 ctx.LineTo(new Point(x,baseY-h*.61),true,false);ctx.LineTo(new Point(x+width,baseY),true,false);}
 c.DrawGeometry(C(top[k]),null,tri);}
 }}}
 for(int i=0;i<4;i++){
 var wing=Geometry.Parse("M0,0 Q4,-0.5 6,3 Q8,-1 13,-2");
 c.PushTransform(new TranslateTransform(379+i*16,43-i*4+(i%2)*9));
 c.DrawGeometry(null,new Pen(C("#BE452C41"),1.1),wing);c.Pop();}
 var fade=Gradient("#29262F","#0029262F",0);
 c.DrawRectangle(fade,null,new Rect(0,0,350,147));c.Pop();}
 d.Freeze();var img=new DrawingImage(d);img.Freeze();return img;}
 Border DashboardHero(){
 var grid=new Grid{Height=147,ClipToBounds=true};
 var back=Box(grid,dark,14,0,0);back.Background=C("#29262F");back.BorderBrush=C("#493842");back.BorderThickness=new Thickness(1);
 var art=new Image{Source=Dusk(),Stretch=Stretch.Fill,HorizontalAlignment=HorizontalAlignment.Right,IsHitTestVisible=false};
 grid.Children.Add(art);
 grid.SizeChanged+=delegate{
 art.Width=Math.Min(690,Math.Max(340,grid.ActualWidth-185));
 grid.Clip=new RectangleGeometry(new Rect(0,0,grid.ActualWidth,grid.ActualHeight),12,12);};
 var intro=new StackPanel{Margin=new Thickness(24,0,16,0),VerticalAlignment=VerticalAlignment.Center};
 var label=new StackPanel{Orientation=Orientation.Horizontal};
 var pulse=Glyph(0xE9D9,accent,16);pulse.Margin=new Thickness(0,0,8,0);label.Children.Add(pulse);
 label.Children.Add(T(Scene.Title,11,accent,true));intro.Children.Add(label);
 activity=T("正在检测直播伴侣…",24,ink,true);activity.Margin=new Thickness(0,9,0,9);intro.Children.Add(activity);
 configLine=T("",13,"#E9DCE5");intro.Children.Add(configLine);grid.Children.Add(intro);return back;}
}
