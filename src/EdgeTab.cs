using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AppDeck {
    internal static class EdgeTabArtwork {
        public static void Draw(Bitmap surface,DockEdge edge,int dpi,bool dark,int gripLength){
            bool vertical=edge==DockEdge.Left||edge==DockEdge.Right;
            float scale=dpi/96f;
            float cross=vertical?surface.Width:surface.Height;
            float along=vertical?surface.Height:surface.Width;
            float width=Math.Min(3f*scale,cross);
            float length=Math.Min(gripLength,along);
            float inset=Math.Min(2f*scale,cross-width);
            if(edge==DockEdge.Right||edge==DockEdge.Bottom)inset=cross-width-inset;
            float start=(along-length)/2;
            var capsule=vertical?new RectangleF(inset,start,width,length):new RectangleF(start,inset,length,width);
            Color accent=dark?Theme.C(0xB6A7FF):Theme.C(0x7155D8);
            Color tip=Color.FromArgb(132,accent);
            Color center=Color.FromArgb(222,accent);
            using(var graphics=Graphics.FromImage(surface)){
                // A layered HWND passes clicks straight through pixels with zero alpha.
                // Alpha 1 keeps the wider target hittable all the way to the screen edge.
                graphics.Clear(Color.FromArgb(1,0,0,0));
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode=PixelOffsetMode.Half;
                using(var path=PaintKit.Round(capsule,width/2))
                using(var gradient=new LinearGradientBrush(capsule,tip,tip,vertical?90f:0f)){
                    gradient.InterpolationColors=new ColorBlend {
                        Positions=new[]{0f,.5f,1f},Colors=new[]{tip,center,tip}
                    };
                    graphics.FillPath(gradient,path);
                }
            }
        }
    }

    internal sealed class EdgeTab:Form {
        const int ToolWindow=0x80, Layered=0x80000, NoActivate=0x08000000;
        DockEdge edge;
        int dpi;
        int gripLength;
        bool fallback;

        public EdgeTab(){
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            TopMost=true;
            StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;
            Text="AppDeck · 移入展开投屏";
            Cursor=Cursors.Hand;
            Theme.Watch(this,RefreshSurface);
        }

        public void Place(Rectangle bounds,DockEdge newEdge,int newDpi,int newGripLength){
            if(Bounds==bounds&&edge==newEdge&&dpi==newDpi&&gripLength==newGripLength)return;
            edge=newEdge;
            dpi=newDpi;
            gripLength=newGripLength;
            Bounds=bounds;
            RefreshSurface();
        }

        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get{var cp=base.CreateParams;cp.ExStyle|=ToolWindow|Layered|NoActivate;return cp;}
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            fallback=false;
            int disableTransitions=1;
            DwmSetWindowAttribute(Handle,3,ref disableTransitions,sizeof(int));
            RefreshSurface();
        }
        protected override void OnPaintBackground(PaintEventArgs e){
            if(fallback)e.Graphics.Clear(Theme.Accent);
        }

        void RefreshSurface(){
            if(!IsHandleCreated||edge==DockEdge.None||dpi<=0||Width<=0||Height<=0)return;
            if(!fallback&&Present())return;
            // Keep a usable recovery target if the display driver rejects per-pixel composition.
            fallback=true;
            SetLayeredWindowAttributes(Handle,0,156,2);
            Invalidate();
        }

        bool Present(){
            var size=Size;
            var origin=Point.Empty;
            var location=Location;
            var blend=new BlendFunction{ConstantAlpha=255,AlphaFormat=1};
            var info=new BitmapInfoHeader {
                Size=Marshal.SizeOf(typeof(BitmapInfoHeader)),Width=size.Width,Height=-size.Height,
                Planes=1,BitsPerPixel=32
            };
            IntPtr memory=CreateCompatibleDC(IntPtr.Zero);
            if(memory==IntPtr.Zero)return false;
            IntPtr bitmap=IntPtr.Zero,oldBitmap=IntPtr.Zero;
            try{
                IntPtr pixels;
                bitmap=CreateDIBSection(memory,ref info,0,out pixels,IntPtr.Zero,0);
                if(bitmap==IntPtr.Zero)return false;
                using(var surface=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,pixels))
                    EdgeTabArtwork.Draw(surface,edge,dpi,Theme.Dark,gripLength);
                oldBitmap=SelectObject(memory,bitmap);
                if(oldBitmap==IntPtr.Zero)return false;
                return UpdateLayeredWindow(Handle,IntPtr.Zero,ref location,ref size,memory,ref origin,0,ref blend,2);
            }finally{
                if(oldBitmap!=IntPtr.Zero)SelectObject(memory,oldBitmap);
                if(bitmap!=IntPtr.Zero)Native.DeleteObject(bitmap);
                DeleteDC(memory);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct BitmapInfoHeader {
            public int Size,Width,Height;
            public ushort Planes,BitsPerPixel;
            public int Compression,ImageSize,XPixelsPerMeter,YPixelsPerMeter,ColorsUsed,ColorsImportant;
        }
        [StructLayout(LayoutKind.Sequential)] struct BlendFunction {
            public byte Operation,Flags,ConstantAlpha,AlphaFormat;
        }
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr device);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr device);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr device,ref BitmapInfoHeader info,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr device,IntPtr bitmap);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Point location,ref Size size,IntPtr memory,ref Point origin,uint colorKey,ref BlendFunction blend,uint flags);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window,uint colorKey,byte alpha,uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    }
}
