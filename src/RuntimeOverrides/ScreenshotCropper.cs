using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using VirtualDesktop.Unlock;

namespace VirtualDesktop.LibraryOverrides
{
    // Screenshot-only processing; never changes the streamed image or game FOV.
    public static class ScreenshotCropper
    {
        private sealed class Pixels
        {
            internal int Width,Height,Stride;
            internal byte[] Color,Gray;
            internal int At(int x,int y) {return Gray[y*Width+x];}
        }
        private struct Band
        {
            internal double Normal,Tangent;
            internal double Ratio {get{return Normal/Math.Max(.05,Tangent);}}
        }
        public static bool TryCrop(byte[] input,out byte[] output,out Rectangle region,out Size original,out string reason)
        {
            output=null;region=Rectangle.Empty;original=Size.Empty;reason="No confident edge crop";
            bool jpeg=input!=null&&input.Length>=3&&input[0]==255&&input[1]==216&&input[2]==255;
            bool png=input!=null&&input.Length>=8&&input[0]==137&&input[1]==80&&input[2]==78&&input[3]==71&&input[4]==13&&input[5]==10&&input[6]==26&&input[7]==10;
            if((!jpeg&&!png)||input.Length>64*1024*1024) {reason="Unsupported screenshot image";return false;}
            try
            {
                using(var stream=new MemoryStream(input,false))using(var image=Image.FromStream(stream,false,true))
                {
                    original=image.Size;
                    if(image.Width<320||image.Height<180||image.Width>16384||image.Height>16384||(long)image.Width*image.Height>24000000)
                    {reason="Screenshot dimensions outside crop limits";return false;}
                    using(var bitmap=new Bitmap(image.Width,image.Height,PixelFormat.Format32bppArgb))
                    {
                        using(var graphics=Graphics.FromImage(bitmap)) {graphics.CompositingMode=CompositingMode.SourceCopy;graphics.DrawImageUnscaled(image,0,0);}
                        var pixels=Read(bitmap);
                        if(pixels==null) {reason="Transparent image retained";return false;}
                        region=Detect(pixels);
                        if(region==new Rectangle(Point.Empty,image.Size))return false;
                        using(var result=bitmap.Clone(region,PixelFormat.Format32bppArgb))using(var encoded=new MemoryStream())
                        {
                            if(jpeg)
                            {
                                var codec=ImageCodecInfo.GetImageEncoders().Single(c=>c.FormatID==ImageFormat.Jpeg.Guid);
                                using(var parameters=new EncoderParameters(1))
                                {parameters.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,95L);result.Save(encoded,codec,parameters);}
                            }
                            else result.Save(encoded,ImageFormat.Png);
                            output=encoded.ToArray();reason="Detected edges plus 5% left-side trim";return true;
                        }
                    }
                }
            }
            catch(Exception error)
            {
                if(!(error is ArgumentException)&&!(error is ExternalException)&&!(error is OutOfMemoryException)&&!(error is InvalidOperationException))throw;
                output=null;region=Rectangle.Empty;reason="Image could not be safely processed";return false;
            }
        }
        private static Pixels Read(Bitmap bitmap)
        {
            var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                var result=new Pixels {Width=bitmap.Width,Height=bitmap.Height,Stride=Math.Abs(data.Stride),Color=new byte[Math.Abs(data.Stride)*bitmap.Height],Gray=new byte[bitmap.Width*bitmap.Height]};
                for(int y=0;y<bitmap.Height;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),result.Color,y*result.Stride,result.Stride);
                for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++)
                {
                    int index=y*result.Stride+x*4;
                    if(result.Color[index+3]!=255)return null;
                    result.Gray[y*result.Width+x]=(byte)((29*result.Color[index]+150*result.Color[index+1]+77*result.Color[index+2])>>8);
                }
                return result;
            }
            finally {bitmap.UnlockBits(data);}
        }
        private static Rectangle Detect(Pixels p)
        {
            var full=new Rectangle(0,0,p.Width,p.Height);
            int left=BlackEdge(p,full,0),right=BlackEdge(p,full,1),top=BlackEdge(p,full,2),bottom=BlackEdge(p,full,3);
            var clean=Rectangle.FromLTRB(left,top,p.Width-right,p.Height-bottom);
            if(clean.Width<Math.Max(160,p.Width/5)||clean.Height<Math.Max(90,p.Height/5))return LeftMargin(full,p.Width);
            int smearLeft=SmearedEdge(p,clean,0),smearRight=SmearedEdge(p,clean,1),smearTop=SmearedEdge(p,clean,2),smearBottom=SmearedEdge(p,clean,3);
            if(smearLeft+smearRight>clean.Width/2)smearLeft=smearRight=0;
            if(smearTop+smearBottom>clean.Height/2)smearTop=smearBottom=0;
            return LeftMargin(Rectangle.FromLTRB(clean.Left+smearLeft,clean.Top+smearTop,clean.Right-smearRight,clean.Bottom-smearBottom),p.Width);
        }
        private static Rectangle LeftMargin(Rectangle region,int originalWidth)
        {
            // Supported FOV tangent presets cover 40–100%. The residual left
            // distortion also occurs at 100%, so reserve this margin even when
            // no black/smeared boundary can be inferred from the pixels.
            int extra=Math.Min((int)Math.Round(originalWidth*.05,MidpointRounding.AwayFromZero),Math.Max(0,region.Width-160));
            return Rectangle.FromLTRB(region.Left+extra,region.Top,region.Right,region.Bottom);
        }
        private static void PointAt(Rectangle r,int side,int depth,int along,out int x,out int y)
        {
            x=side==0?r.Left+depth:side==1?r.Right-1-depth:r.Left+along;
            y=side==2?r.Top+depth:side==3?r.Bottom-1-depth:r.Top+along;
        }
        private static int BlackEdge(Pixels p,Rectangle r,int side)
        {
            int length=side<2?r.Width:r.Height,span=side<2?r.Height:r.Width,step=Math.Max(1,span/512),limit=length*2/5;
            int depth=0;
            for(;depth<limit;depth++)
            {
                int count=0,black=0;long sum=0;
                for(int t=0;t<span;t+=step)
                {
                    int x,y;PointAt(r,side,depth,t,out x,out y);int index=y*p.Stride+x*4;
                    int max=Math.Max(p.Color[index],Math.Max(p.Color[index+1],p.Color[index+2]));
                    count++;if(max<=10)black++;sum+=max;
                }
                if(black<count*.995||sum>count*3)break;
            }
            if(depth<2||depth==limit)return 0;
            // A real border needs a broad, brighter content boundary. Flat black
            // scenes and dark, gradual edge shading do not establish that boundary.
            int bright=0,total=0;
            for(int d=depth;d<Math.Min(depth+8,length);d++)for(int t=span/10;t<span-span/10;t+=step)
            {int x,y;PointAt(r,side,d,t,out x,out y);total++;if(p.At(x,y)>=18)bright++;}
            return bright>=total*.35?depth:0;
        }
        private static Band Measure(Pixels p,Rectangle r,int side,int begin,int end,int segment=-1)
        {
            int span=side<2?r.Height:r.Width;int start=span/10,stop=span-span/10;
            if(segment>=0) {int size=(stop-start)/8;start+=segment*size;stop=start+size;}
            int step=Math.Max(1,span/240),count=0;double normal=0,tangent=0;
            for(int d=begin;d<end;d+=2)for(int t=start;t<stop;t+=step)
            {
                int x,y;PointAt(r,side,d,t,out x,out y);
                int nx=x+(side==0?1:side==1?-1:0),ny=y+(side==2?1:side==3?-1:0);
                int tx=x+(side>=2?1:0),ty=y+(side<2?1:0);
                if(nx<0||ny<0||nx>=p.Width||ny>=p.Height||tx>=p.Width||ty>=p.Height)continue;
                int value=p.At(x,y);normal+=Math.Abs(value-p.At(nx,ny));tangent+=Math.Abs(value-p.At(tx,ty));count++;
            }
            return count==0?new Band():new Band {Normal=normal/count,Tangent=tangent/count};
        }
        private static int SmearedEdge(Pixels p,Rectangle r,int side)
        {
            int length=side<2?r.Width:r.Height,bin=Math.Max(4,length/100),skip=Math.Max(2,length/200);
            var seed=Measure(p,r,side,skip,Math.Max(skip+2,bin*4));
            if(seed.Tangent<.4||seed.Ratio>.30)return 0;
            int supported=0;
            for(int segment=0;segment<8;segment++)
            {var sample=Measure(p,r,side,skip,bin*4,segment);if(sample.Tangent>=.3&&sample.Ratio<=.35)supported++;}
            if(supported<6)return 0;
            var reference=Measure(p,r,side,length*30/100,length*45/100);
            if(reference.Ratio<.55||reference.Normal<Math.Max(.4,seed.Normal*3))return 0;
            double threshold=Math.Max(.45,Math.Min(.8,reference.Ratio*.58));
            // Require a sustained transition to useful detail before trimming;
            // uniformly soft backgrounds, depth of field and uncertain edges stay.
            for(int d=bin*4;d+bin*3<=length*30/100;d+=bin)
            {
                bool good=true;
                for(int i=0;i<3;i++)
                {var sample=Measure(p,r,side,d+i*bin,d+(i+1)*bin);if(sample.Ratio<threshold||sample.Normal<Math.Max(.35,seed.Normal*3))good=false;}
                if(good)return d;
            }
            return 0;
        }
        public static string SaveWithOriginal(string path,byte[] image,byte[] original,out string backup)
        {
            string folder=Path.Combine(Path.GetDirectoryName(path),"Originals");Directory.CreateDirectory(folder);
            backup=ScreenshotNaming.SaveNew(Path.Combine(folder,Path.GetFileName(path)),original);
            // Save the untouched bytes first. A failed crop write can never leave
            // the user with only a lossy/reduced image.
            return ScreenshotNaming.SaveNew(Path.Combine(Path.GetDirectoryName(path),Path.GetFileName(backup)),image);
        }
    }
}
