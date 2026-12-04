using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using VirtualDesktop.LibraryOverrides;

class ScreenshotCropTests
{
    static int checks;
    static void Check(bool condition,string name) {if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
    static byte[] Fixture(Rectangle content,int smear=0,bool smooth=false,bool dark=false,bool jpeg=false)
    {
        using(var bitmap=new Bitmap(1000,600,PixelFormat.Format24bppRgb))
        {
            var data=bitmap.LockBits(new Rectangle(0,0,1000,600),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
            try
            {
                byte[] pixels=new byte[data.Stride*600];var random=new Random(337);int[] stripe=Enumerable.Range(0,600).Select(y=>random.Next(30,220)).ToArray();
                for(int y=0;y<600;y++)for(int x=0;x<1000;x++)
                {
                    int value=content.Contains(x,y)?random.Next(30,220):0;
                    if(smear>0&&x<smear) {double t=Math.Pow((double)x/smear,3);value=(int)(stripe[y]*(1-t)+value*t);}
                    if(smooth&&x<200)value=40+y/12;
                    if(dark)value=2;
                    int offset=y*data.Stride+x*3;pixels[offset]=pixels[offset+1]=pixels[offset+2]=(byte)value;
                }
                Marshal.Copy(pixels,0,data.Scan0,pixels.Length);
            }
            finally {bitmap.UnlockBits(data);}
            using(var output=new MemoryStream()) {bitmap.Save(output,jpeg?ImageFormat.Jpeg:ImageFormat.Png);return output.ToArray();}
        }
    }
    static bool Crop(byte[] bytes,out byte[] cropped,out Rectangle region)
    {Size original;string reason;return ScreenshotCropper.TryCrop(bytes,out cropped,out region,out original,out reason);}
    static int Main(string[] args)
    {
        try
        {
            string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
            var content=new Rectangle(40,20,900,550);var original=Fixture(content);byte[] cropped;Rectangle region;
            Check(Crop(original,out cropped,out region)&&region==new Rectangle(90,20,850,550),"Detected borders receive an additional 5% of original width on the left");
            using(var input=Image.FromStream(new MemoryStream(original)))using(var output=Image.FromStream(new MemoryStream(cropped)))
                Check(output.Size==region.Size&&output.RawFormat.Guid==ImageFormat.Png.Guid&&((Bitmap)input).GetPixel(105,65)==((Bitmap)output).GetPixel(15,45),"PNG crop preserves native pixels without resizing or stretching");
            string backup;string saved=ScreenshotCropper.SaveWithOriginal(Path.Combine(folder,"fixture.png"),cropped,original,out backup);
            Check(File.ReadAllBytes(backup).SequenceEqual(original)&&Path.GetDirectoryName(backup)==Path.Combine(folder,"Originals")&&File.ReadAllBytes(saved).SequenceEqual(cropped),"Untouched screenshot is preserved in Originals before the crop is saved");
            string duplicate=ScreenshotCropper.SaveWithOriginal(Path.Combine(folder,"fixture.png"),cropped,original,out backup);
            Check(duplicate!=saved&&File.ReadAllBytes(saved).SequenceEqual(cropped),"Repeated cropped captures never overwrite earlier files");
            Check(Crop(Fixture(new Rectangle(0,0,1000,600)),out cropped,out region)&&region==new Rectangle(50,0,950,600),"Full-FOV screenshot without detectable borders still gets the fixed left margin");
            Check(Crop(Fixture(new Rectangle(0,0,1000,600),dark:true),out cropped,out region)&&region==new Rectangle(50,0,950,600),"Uniform dark scene gets only the fixed margin and no guessed black-border crop");
            Check(Crop(Fixture(new Rectangle(0,0,1000,600),smooth:true),out cropped,out region)&&region==new Rectangle(50,0,950,600),"Natural low-detail scene gets only the requested fixed margin");
            var smear=Fixture(new Rectangle(0,0,1000,600),200);
            Check(Crop(smear,out cropped,out region)&&region.Left>=180&&region.Left<=300&&region.Right==1000&&region.Height==600,"Strong smeared band plus fixed left margin are removed without changing other bounds");
            File.WriteAllBytes(Path.Combine(folder,"smear-input.png"),smear);File.WriteAllBytes(Path.Combine(folder,"smear-cropped.png"),cropped);
            using(var rotated=(Bitmap)Image.FromStream(new MemoryStream(smear)))using(var encoded=new MemoryStream())
            {
                rotated.RotateFlip(RotateFlipType.Rotate90FlipNone);rotated.Save(encoded,ImageFormat.Png);
                Check(Crop(encoded.ToArray(),out cropped,out region)&&region.Top>0&&region.Left==30,"Top smear detection and 5% left margin compose independently");
            }
            Check(Crop(Fixture(content,jpeg:true),out cropped,out region),"JPEG screenshot with black borders is cropped");
            using(var output=Image.FromStream(new MemoryStream(cropped)))Check(output.RawFormat.Guid==ImageFormat.Jpeg.Guid,"JPEG input stays JPEG after cropping");
            Check(!Crop(new byte[]{1,2,3,4},out cropped,out region)&&cropped==null,"Invalid or unsupported image bytes safely remain original");
            Check(!Crop(new byte[]{137,80,78,71,13,10,26,10},out cropped,out region),"Damaged PNG is rejected without losing screenshot data");
            using(var transparent=new Bitmap(400,300,PixelFormat.Format32bppArgb))using(var encoded=new MemoryStream())
            {transparent.Save(encoded,ImageFormat.Png);Check(!Crop(encoded.ToArray(),out cropped,out region),"Transparent images are retained rather than flattened");}
            for(int i=1;i<args.Length;i++)
            {
                Size size;string reason;bool changed=ScreenshotCropper.TryCrop(File.ReadAllBytes(args[i]),out cropped,out region,out size,out reason);
                Console.WriteLine("SAMPLE "+Path.GetFileName(args[i])+": "+size+" -> "+region+"; changed="+changed+"; "+reason);
                if(changed)File.WriteAllBytes(Path.Combine(folder,Path.GetFileNameWithoutExtension(args[i])+"-cropped"+Path.GetExtension(args[i])),cropped);
            }
            Console.WriteLine("Screenshot crop checks passed: "+checks);return 0;
        }
        catch(Exception error) {Console.WriteLine(error);return 1;}
    }
}
