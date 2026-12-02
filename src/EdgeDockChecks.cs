using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AppDeck {
    internal static class EdgeDockChecks {
        static void Check(bool ok,string name){if(!ok)throw new Exception("edge dock: "+name);}
        public static void Geometry(){
            var area=new Rectangle(-1920,40,1920,1040);var size=new Size(360,600);
            foreach(DockEdge edge in new[]{DockEdge.Left,DockEdge.Right,DockEdge.Top,DockEdge.Bottom}){
                var aligned=EdgeDockLayout.Align(new Rectangle(-1500,200,size.Width,size.Height),area,edge);
                Check(EdgeDockLayout.Nearest(aligned,area,14,edge)==edge,"all four edges on a negative-coordinate monitor");
                Check(aligned.Size==size&&area.Contains(aligned),"snapping preserves dimensions and respects working area");
                foreach(int dpi in new[]{96,144,192}){
                    int gripLength;
                    var hit=EdgeDockLayout.Tab(aligned,area,edge,dpi,out gripLength);
                    bool vertical=edge==DockEdge.Left||edge==DockEdge.Right;
                    bool atEdge=edge==DockEdge.Left?hit.Left==area.Left:edge==DockEdge.Right?hit.Right==area.Right:edge==DockEdge.Top?hit.Top==area.Top:hit.Bottom==area.Bottom;
                    int offset=vertical?hit.Top-aligned.Top:hit.Left-aligned.Left;
                    int remaining=vertical?aligned.Bottom-hit.Bottom:aligned.Right-hit.Right;
                    Check(area.Contains(hit)&&atEdge&&offset>0&&Math.Abs(offset-remaining)<=1,"centered target at "+edge+" at DPI "+dpi);
                    int edgeLength=vertical?aligned.Height:aligned.Width;
                    Check(Math.Abs(gripLength-edgeLength*.4)<=.5,"grip uses 40% of the docked edge at "+edge+" at DPI "+dpi);
                }
                var hidden=EdgeDockLayout.Retracted(aligned,area,edge);var visible=Rectangle.Intersect(hidden,area);
                Check(hidden.Size==size&&(visible.Width==0||visible.Height==0),"first reveal frame does not expose a full-length window edge");
                Check(EdgeDockLayout.Interpolate(aligned,hidden,0)==aligned&&EdgeDockLayout.Interpolate(aligned,hidden,1)==hidden,"animation endpoints preserve window geometry");
            }
            Check(EdgeDockLayout.Nearest(new Rectangle(-1200,200,360,600),area,14)==DockEdge.None,"free windows do not dock");
            Check(EdgeDockLayout.Nearest(new Rectangle(area.Left+14,200,360,600),area,14)==DockEdge.Left&&EdgeDockLayout.Nearest(new Rectangle(area.Left+15,200,360,600),area,14)==DockEdge.None,"snap threshold boundary");
            Check(EdgeDockLayout.Nearest(new Rectangle(area.Left,area.Top,360,600),area,14,DockEdge.Top)==DockEdge.Top,"corner keeps preferred edge");
            Check(EdgeDockLayout.Align(new Rectangle(-1500,-100,360,1600),area,DockEdge.Left).Top==area.Top,"oversized windows keep their title accessible");
            var monitors=new[]{new DockDisplay{Name="left",Area=area},new DockDisplay{Name="right",Area=new Rectangle(0,0,1920,1040)}};
            Check(EdgeDockLayout.DisplayFor(new Rectangle(-100,100,600,600),monitors).Name=="right","monitor selection follows greatest overlap");
        }
        public static int Desktop(string folder){
            Directory.CreateDirectory(folder);int result=1;
            using(var runner=new Runner()){runner.Shown+=async(s,e)=>{
                try{await Windows(folder);File.WriteAllText(Path.Combine(folder,"edge-dock-check.txt"),"PASS: centered grips span 40% of visible portrait, landscape and oversized window edges at 96/144/192 DPI, with padded hover targets; translucent rounded gradient artwork in both themes; native hit testing at all four physical edges; continuous handoff between the grip and sliding host including cancellation; four-edge native move messages; cumulative pointer movement detaches; 220 ms hide / 40 ms hover delays; 140 ms clipped slide with unchanged HWND and dimensions; no activation on hover; menu/dialog/drag pause; pin preservation; minimize/maximize; tray integration; monitor work-area change and disconnect; disposal; main-window isolation; cast and main caption close buttons; immediate hide with delayed cleanup; responsive UI while pending; failed return restores window; retry and duplicate-close coalescing; stable wireless dialog across discovery pulses and missed advertisements; vertical-only scrolling. Real HWND operations with injected pointer, hit target, time and display topology on the primary monitor; no physical cursor movement or Android device access. Physical mouse feel and actual scrcpy playback require separate acceptance.\r\n",Encoding.UTF8);result=0;}
                catch(Exception ex){File.WriteAllText(Path.Combine(folder,"edge-dock-check.txt"),ex.ToString(),Encoding.UTF8);}
                finally{runner.Close();}
            };Application.Run(runner);}return result;
        }
        static async Task Windows(string folder){
            Geometry();CheckTabArtwork(folder);var area=Screen.PrimaryScreen.WorkingArea;long now=0;bool busy=false,occluded=false;Point point=new Point(area.Right+100,area.Bottom+100);
            var screens=new[]{new DockDisplay{Name="test",Area=area}};Process childProcess=null;IntPtr child=IntPtr.Zero;
            using(var focus=new Form{Text="AppDeck focus check",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(area.Left+area.Width/2,area.Top+area.Height/2,120,90)})
            using(var form=new CheckForm{Text="AppDeck edge check",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(area.Left+90,area.Top+100,360,300),TopMost=true}){
                EdgeDockController controller=null;
                form.DockController=controller=new EdgeDockController(form,()=>busy,()=>point,()=>now,()=>screens,p=>occluded?IntPtr.Zero:controller.Collapsed&&controller.TabBounds.Contains(p)?controller.TabHandle:form.Bounds.Contains(p)?Native.GetAncestor(child==IntPtr.Zero?form.Body.Handle:child,2):IntPtr.Zero);
                var dock=form.DockController;form.Show();focus.Show();await Task.Delay(50);
                if(form.NativeBorderApplied){int thickness;Check(DwmGetWindowAttribute(form.Handle,37,out thickness,4)==0&&thickness>0,"DWM reports a visible native frame border");}
                try{
                    childProcess=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--edge-test-child"){UseShellExecute=false,CreateNoWindow=true});
                    bool ready=await Task.Run(()=>childProcess.WaitForInputIdle(5000));Check(ready,"test child starts");
                    for(int attempt=0;attempt<20&&child==IntPtr.Zero;attempt++){EnumWindows((h,p)=>{uint pid;Native.GetWindowThreadProcessId(h,out pid);if(pid==childProcess.Id&&Native.IsWindowVisible(h)){child=h;return false;}return true;},IntPtr.Zero);if(child==IntPtr.Zero)await Task.Delay(50);}
                    Check(child!=IntPtr.Zero,"foreign child HWND exists");Native.Embed(child,form.Body.Handle);Native.MoveWindow(child,0,0,form.Body.Width,form.Body.Height,true);
                    var ownerHandle=form.Handle;var originalSize=form.Size;
                    foreach(DockEdge edge in new[]{DockEdge.Left,DockEdge.Right,DockEdge.Top,DockEdge.Bottom}){
                        Drag(form,EdgeDockLayout.Align(new Rectangle(area.Left+90,area.Top+100,form.Width,form.Height),area,edge));
                        Check(dock.Edge==edge,"native drag docks "+edge);focus.Activate();await Task.Delay(25);
                        point=form.Body.PointToScreen(new Point(30,30));now+=700;dock.Poll();now+=700;dock.Poll();
                        Check(form.Visible&&!dock.Collapsed,"pointer in embedded child prevents collapse");
                        bool gripPresentAtHide=false;
                        EventHandler onHostHidden=(sender,args)=>{if(!form.Visible)gripPresentAtHide=Native.IsWindowVisible(dock.TabHandle);};
                        form.VisibleChanged+=onHostHidden;
                        point=new Point(area.Right+100,area.Bottom+100);now+=300;dock.Poll();now+=219;dock.Poll();Check(!dock.Collapsed&&!dock.Animating,"collapse delay");now+=2;dock.Poll();
                        Check(dock.Animating&&form.Visible,"collapse starts a slide instead of disappearing");now+=70;dock.Poll();Check(form.Bounds!=dock.ExpandedBounds&&form.Size==originalSize,"animation moves without resizing");now+=80;dock.Poll();
                        form.VisibleChanged-=onHostHidden;
                        Check(gripPresentAtHide,"grip is visible before the host disappears: "+edge);
                        Check(dock.Collapsed&&!form.Visible&&Native.IsWindow(form.Handle)&&Native.IsWindow(child),"collapse keeps both HWNDs "+edge);
                        Check(Native.GetParent(child)==form.Body.Handle&&form.Handle==ownerHandle&&form.Size==originalSize,"native child parent and size preserved "+edge);
                        Check(area.Contains(dock.TabBounds),"strip stays within working area "+edge);
                        int activations=form.Activations;
                        var hit=dock.TabBounds;
                        var strip=dock.TabHandle;
                        bool vertical=edge==DockEdge.Left||edge==DockEdge.Right;
                        var ownerOnScreen=Rectangle.Intersect(dock.ExpandedBounds,area);
                        int edgeLength=vertical?ownerOnScreen.Height:ownerOnScreen.Width;
                        Check((vertical?hit.Height:hit.Width)>=edgeLength*.4,"native hover area spans the proportional grip: "+edge);
                        // Hover near the tip, outside the old fixed-length grip's center.
                        point=new Point(hit.Left+hit.Width/8,hit.Top+hit.Height/8);
                        if(edge==DockEdge.Left)point.X=hit.Left;
                        if(edge==DockEdge.Right)point.X=hit.Right-1;
                        if(edge==DockEdge.Top)point.Y=hit.Top;
                        if(edge==DockEdge.Bottom)point.Y=hit.Bottom-1;
                        Check(Native.WindowFromPoint(new ScreenPoint(point))==strip,"native edge hit works outside the painted capsule: "+edge);
                        now+=40;dock.Poll();now+=39;dock.Poll();Check(dock.Collapsed,"hover delay");now+=2;dock.Poll();
                        Check(dock.Animating&&form.Visible&&Native.IsWindowVisible(strip),"first reveal frame keeps the grip visible: "+edge);
                        now+=16;dock.Poll();
                        Check(form.Bounds.Contains(hit)&&!Native.IsWindowVisible(strip),"the entering window covers the target when it takes over: "+edge);
                        FinishAnimation(dock,ref now);
                        Check(!Native.IsWindowVisible(strip),"grip stays hidden through the rest of the reveal: "+edge);
                        Check(!dock.Collapsed&&form.Visible&&form.Bounds==dock.ExpandedBounds&&form.TopMost,"hover reveals without changing pin "+edge);
                        Check(form.Activations==activations,"hover does not activate "+edge);
                    }
                    point=new Point(area.Right+100,area.Bottom+100);
                    Collapse(dock,ref now);
                    var handoffGrip=dock.TabHandle;
                    point=new Point(dock.TabBounds.Left+dock.TabBounds.Width/2,dock.TabBounds.Top+dock.TabBounds.Height/2);
                    now+=50;dock.Poll();now+=41;dock.Poll();
                    Check(dock.Animating&&Native.IsWindowVisible(handoffGrip),"handoff is pending when the session becomes busy");
                    busy=true;now+=5;dock.Poll();
                    Check(!dock.Animating&&form.Visible&&form.Bounds==dock.ExpandedBounds&&!Native.IsWindowVisible(handoffGrip),"interrupted reveal restores the host and retires the grip");
                    point=new Point(area.Right+100,area.Bottom+100);now+=1000;dock.Poll();now+=1000;dock.Poll();Check(!dock.Collapsed,"open menu pauses collapse");busy=false;
                    using(var dialog=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(area.Left+area.Width/2,area.Top+100,120,90)}){
                        dialog.Show(form);now+=1000;dock.Poll();now+=1000;dock.Poll();Check(!dock.Collapsed,"owned dialog pauses collapse");dialog.Close();
                    }
                    SendMessage(form.Handle,0x231,IntPtr.Zero,IntPtr.Zero);now+=1000;dock.Poll();now+=1000;dock.Poll();Check(!dock.Collapsed,"dragging pauses collapse");SendMessage(form.Handle,0x232,IntPtr.Zero,IntPtr.Zero);
                    point=form.Body.PointToScreen(new Point(30,30));occluded=true;Collapse(dock,ref now);Check(dock.Collapsed,"another window covering the pointer counts as leaving");occluded=false;
                    dock.Enabled=false;dock.Enabled=true;form.TopMost=false;
                    Drag(form,EdgeDockLayout.Align(form.Bounds,area,DockEdge.Left));point=new Point(area.Right+100,area.Bottom+100);Collapse(dock,ref now);
                    point=new Point(dock.TabBounds.Left+dock.TabBounds.Width/2,dock.TabBounds.Top+dock.TabBounds.Height/2);now+=100;dock.Poll();now+=45;dock.Poll();FinishAnimation(dock,ref now);Check(form.Visible&&!form.TopMost,"hover preserves an unpinned window");form.TopMost=true;
                    Drag(form,new Rectangle(area.Left,area.Top+100,360,300));
                    point=form.Caption.PointToScreen(new Point(70,20));SendMessage(form.Handle,0x231,IntPtr.Zero,IntPtr.Zero);
                    for(int step=0;step<8;step++){point.Offset(5,0);var proposal=form.Bounds;proposal.Offset(5,0);form.Bounds=Moving(form,proposal);}
                    SendMessage(form.Handle,0x232,IntPtr.Zero,IntPtr.Zero);Check(dock.Edge==DockEdge.None&&form.Left>=area.Left+35,"small consecutive mouse movements detach from the edge");
                    Drag(form,new Rectangle(area.Left+area.Width/2-180,area.Top+area.Height/2-150,360,300));Check(dock.Edge==DockEdge.None,"dragging away undocks");
                    now+=1000;dock.Poll();now+=1000;dock.Poll();Check(form.Visible,"free window remains visible");
                    Drag(form,EdgeDockLayout.Align(form.Bounds,area,DockEdge.Left));form.WindowState=FormWindowState.Maximized;await Task.Delay(25);Check(dock.Edge==DockEdge.None&&!dock.Collapsed,"maximizing cancels docking");form.WindowState=FormWindowState.Normal;
                    Drag(form,EdgeDockLayout.Align(new Rectangle(area.Left+90,area.Top+100,360,300),area,DockEdge.Left));form.WindowState=FormWindowState.Minimized;await Task.Delay(25);Check(dock.Edge==DockEdge.None,"minimize has no reveal strip");form.WindowState=FormWindowState.Normal;
                    Drag(form,EdgeDockLayout.Align(new Rectangle(area.Left+90,area.Top+100,360,300),area,DockEdge.Right));point=new Point(area.Right+100,area.Bottom+100);Collapse(dock,ref now);Check(dock.Collapsed,"collapsed before monitor change");
                    var newArea=new Rectangle(area.Left+30,area.Top+20,area.Width-70,area.Height-50);screens=new[]{new DockDisplay{Name="test",Area=newArea}};now+=1100;dock.Poll();Check(newArea.Contains(dock.TabBounds),"working area change moves strip");
                    screens=new[]{new DockDisplay{Name="replacement",Area=area}};now+=1100;dock.Poll();Check(form.Visible&&!dock.Collapsed&&dock.Edge==DockEdge.None&&area.Contains(form.Bounds),"removed monitor restores reachable window");
                    form.DrawToBitmapAndSave(Path.Combine(folder,"edge-dock-window.png"));
                    foreach(bool disconnectMidSlide in new[]{false,true}){
                        Drag(form,EdgeDockLayout.Align(form.Bounds,area,DockEdge.Right));
                        now+=1000;dock.Poll();now+=230;dock.Poll();
                        if(!disconnectMidSlide)FinishAnimation(dock,ref now);
                        Check(disconnectMidSlide?dock.Animating:dock.Collapsed,"session is retracting or retracted before USB loss");
                        var strip=dock.TabHandle;
                        var stripBounds=dock.TabBounds;
                        busy=true;
                        Check(dock.ReleaseOnDisconnect(),"disconnected retracted window requests a tray entry");
                        Check(dock.Edge==DockEdge.None&&!dock.Collapsed&&!dock.Animating&&!Native.IsWindow(strip),"disconnect releases the dock and destroys its native strip even while the session is busy");
                        point=new Point(stripBounds.Left,stripBounds.Top+8);
                        now+=1000;dock.Poll();
                        Check(!Native.IsWindowVisible(strip)&&!dock.ReleaseOnDisconnect(),"repeated disconnect and hover cannot revive the strip");
                        busy=false;point=new Point(area.Right+100,area.Bottom+100);form.Show();
                    }
                    Drag(form,EdgeDockLayout.Align(form.Bounds,area,DockEdge.Left));Collapse(dock,ref now);dock.Enabled=false;Check(form.Visible&&!dock.Collapsed&&dock.Edge==DockEdge.None,"disabling reveals collapsed window");
                    Check(Native.IsWindow(child)&&form.Handle==ownerHandle,"full cycle preserves native child");
                    var stripHandle=dock.TabHandle;dock.Dispose();Check(!Native.IsWindow(stripHandle)&&Native.IsWindow(child),"disposal removes only the reveal strip");
                }finally{
                    if(child!=IntPtr.Zero&&Native.IsWindow(child))Native.PostMessage(child,0x10,IntPtr.Zero,IntPtr.Zero);
                    if(childProcess!=null){if(!childProcess.WaitForExit(2000))childProcess.Kill();childProcess.Dispose();}
                    dock.Dispose();form.Close();focus.Close();
                }
            }
            using(var cast=new CastForm("preview",new AndroidApp{Name="贴边测试",Package="io.appdeck.edgecheck"},"贴边测试",0,false,false,false,false,true,edgeAutoHide:false)){
                cast.StartPosition=FormStartPosition.Manual;cast.Bounds=new Rectangle(area.Left+120,area.Top+100,360,520);cast.Show();await Task.Delay(25);
                Drag(cast,EdgeDockLayout.Align(cast.Bounds,area,DockEdge.Left));Check(!cast.EdgeDock.Enabled&&cast.EdgeDock.Edge==DockEdge.None,"new cast honors disabled auto-hide preference");
                cast.EdgeDock.Enabled=true;
                Drag(cast,EdgeDockLayout.Align(cast.Bounds,area,DockEdge.Left));Check(cast.EdgeDock.Edge==DockEdge.Left,"cast window owns docking controller");
                var handle=cast.Handle;cast.HideToTray();Check(cast.HiddenToTray&&!cast.Visible&&!cast.EdgeDock.Collapsed,"Alt+W tray behavior remains distinct");
                cast.RestoreFromTray();Check(cast.Visible&&!cast.HiddenToTray&&cast.Handle==handle,"tray restoration preserves cast HWND");
                cast.ConnectionUnavailable();
                Check(cast.Visible&&!cast.HiddenToTray&&cast.EdgeDock.Edge==DockEdge.None,"disconnect releases expanded cast without hiding its reconnect window");
                await cast.StopAndClose();
            }
            using(var main=new MainForm(new[]{"--preview"})){
                main.StartPosition=FormStartPosition.Manual;main.Location=new Point(area.Left+30,area.Top+30);main.CreateControl();var before=main.Bounds;
                var result=Moving(main,new Rectangle(area.Left+8,before.Top,before.Width,before.Height));Check(result.Left==area.Left+8,"main window has no snap controller");
            }
            using(var cast=new CastForm("preview",new AndroidApp{Name="延迟关闭回归",Package="io.appdeck.delayedclose"},"延迟关闭回归",0,false,false,false,false,true)){
                cast.StartPosition=FormStartPosition.Manual;cast.Bounds=new Rectangle(area.Left+100,area.Top+100,360,520);cast.Show();await Task.Delay(25);
                var cleanup=new TaskCompletionSource<bool>();int calls=0;cast.CloseCleanupForChecks=()=>{calls++;return cleanup.Task;};var watch=Stopwatch.StartNew();
                CloseButton(cast).PerformClick();var closing=cast.StopAndClose();
                Check(!cast.Visible&&cast.ClosingRequested&&!cast.IsDisposed&&watch.ElapsedMilliseconds<200,"close immediately hides the window while preserving cleanup ownership");
                Check(Object.ReferenceEquals(closing,cast.StopAndClose()),"repeated close shares one cleanup operation");
                int ticks=0;using(var pulse=new System.Windows.Forms.Timer{Interval=20}){pulse.Tick+=(s,e)=>ticks++;pulse.Start();await Task.Delay(160);pulse.Stop();}
                Check(ticks>=2&&calls==1&&!cast.IsDisposed,"slow cleanup keeps the UI responsive and the host alive");
                cleanup.SetResult(false);await closing;Check(cast.Visible&&cast.Enabled&&!cast.ClosingRequested&&!cast.IsDisposed,"failed task return restores a usable window");
                cast.CloseCleanupForChecks=()=>Task.FromResult(true);await cast.StopAndClose();Check(cast.IsDisposed,"retry closes after cleanup succeeds");
            }
            using(var cast=new CastForm("preview",new AndroidApp{Name="关闭回归",Package="io.appdeck.closecheck"},"关闭回归",0,false,false,false,false,true)){
                cast.StartPosition=FormStartPosition.Manual;cast.Bounds=new Rectangle(area.Left+100,area.Top+100,360,520);cast.Show();await Task.Delay(25);
                CloseButton(cast).PerformClick();for(int retry=0;retry<20&&!cast.IsDisposed;retry++)await Task.Delay(25);Check(cast.IsDisposed,"cast caption close button completes cleanup");
            }
            using(var main=new MainForm(new[]{"--preview"})){
                main.StartPosition=FormStartPosition.Manual;main.Location=new Point(area.Left+20,area.Top+20);main.Show();await Task.Delay(25);
                CloseButton(main).PerformClick();for(int retry=0;retry<20&&!main.IsDisposed;retry++)await Task.Delay(25);Check(main.IsDisposed,"main caption close button exits with no active leases");
            }
            await WirelessDialogChecks.Run(folder);
        }
        static void CheckTabArtwork(string folder){
            const int dpi=144;
            var area=new Rectangle(0,0,360,210);
            CheckProportionalTabLengths();
            foreach(bool dark in new[]{false,true}){
                using(var preview=new Bitmap(area.Width,area.Height))
                using(var canvas=Graphics.FromImage(preview)){
                    canvas.Clear(dark?Color.FromArgb(38,40,46):Color.FromArgb(239,240,243));
                    foreach(DockEdge edge in new[]{DockEdge.Left,DockEdge.Right,DockEdge.Top,DockEdge.Bottom}){
                        int gripLength;
                        var hit=EdgeDockLayout.Tab(area,area,edge,dpi,out gripLength);
                        using(var grip=new Bitmap(hit.Width,hit.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
                            EdgeTabArtwork.Draw(grip,edge,dpi,dark,gripLength);
                            int maxAlpha;
                            var ink=MeasureCapsule(grip,out maxAlpha);
                            int left=ink.Left,top=ink.Top,right=ink.Right-1,bottom=ink.Bottom-1;
                            Check(right>=left&&bottom>=top&&left>0&&top>0&&right<grip.Width-1&&bottom<grip.Height-1,"visible capsule fits inside its hover area: "+edge);
                            Check(maxAlpha>80&&maxAlpha<255,"translucent capsule: "+edge);
                            int cx=(left+right)/2,cy=(top+bottom)/2;
                            bool vertical=edge==DockEdge.Left||edge==DockEdge.Right;
                            Point near=vertical?new Point(cx,(top*3+bottom)/4):new Point((left*3+right)/4,cy);
                            Point far=vertical?new Point(cx,(top+bottom*3)/4):new Point((left+right*3)/4,cy);
                            var middle=grip.GetPixel(cx,cy);
                            Check(grip.GetPixel(near.X,near.Y)!=middle||grip.GetPixel(far.X,far.Y)!=middle,"gradient varies along capsule: "+edge);
                            Check(grip.GetPixel(left,top).A<middle.A&&grip.GetPixel(right,bottom).A<middle.A,"rounded capsule tips: "+edge);
                            canvas.DrawImageUnscaled(grip,hit.Location);
                        }
                    }
                    preview.Save(Path.Combine(folder,dark?"edge-grip-dark.png":"edge-grip-light.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        static void CheckProportionalTabLengths(){
            var workArea=new Rectangle(-1280,40,1280,960);
            var windowSizes=new[]{new Size(360,821),new Size(1001,401),new Size(1700,1300)};
            foreach(var size in windowSizes)
            foreach(DockEdge edge in new[]{DockEdge.Left,DockEdge.Right,DockEdge.Top,DockEdge.Bottom})
            foreach(int dpi in new[]{96,144,192}){
                bool vertical=edge==DockEdge.Left||edge==DockEdge.Right;
                var window=EdgeDockLayout.Align(new Rectangle(workArea.Location,size),workArea,edge);
                var visible=Rectangle.Intersect(window,workArea);
                int visibleEdge=vertical?visible.Height:visible.Width;
                int gripLength;
                var hit=EdgeDockLayout.Tab(window,workArea,edge,dpi,out gripLength);
                using(var grip=new Bitmap(hit.Width,hit.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
                    EdgeTabArtwork.Draw(grip,edge,dpi,false,gripLength);
                    int maxAlpha;
                    var ink=MeasureCapsule(grip,out maxAlpha);
                    int inkLength=vertical?ink.Height:ink.Width;
                    int leading=vertical?ink.Top:ink.Left;
                    int trailing=vertical?hit.Height-ink.Bottom:hit.Width-ink.Right;
                    string description=edge+" "+size+" at "+dpi+" DPI";
                    Check(Math.Abs(inkLength-visibleEdge*.4)<=2,"painted length follows 40% of the visible window edge: "+description);
                    Check(Math.Abs(leading-trailing)<=2&&Math.Abs(leading-14*dpi/96.0)<=2,"both tips leave a DPI-scaled hover margin: "+description);
                }
            }
        }
        static Rectangle MeasureCapsule(Bitmap grip,out int maxAlpha){
            int left=grip.Width,top=grip.Height,right=-1,bottom=-1;
            maxAlpha=0;
            for(int y=0;y<grip.Height;y++){
                for(int x=0;x<grip.Width;x++){
                    int alpha=grip.GetPixel(x,y).A;
                    maxAlpha=Math.Max(maxAlpha,alpha);
                    if(alpha<=8)continue;
                    left=Math.Min(left,x);right=Math.Max(right,x);
                    top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                }
            }
            return right<left?Rectangle.Empty:Rectangle.FromLTRB(left,top,right+1,bottom+1);
        }
        static void Drag(Form form,Rectangle target){
            SendMessage(form.Handle,0x231,IntPtr.Zero,IntPtr.Zero);form.Bounds=Moving(form,target);SendMessage(form.Handle,0x232,IntPtr.Zero,IntPtr.Zero);
        }
        static void Collapse(EdgeDockController dock,ref long now){now+=1000;dock.Poll();now+=230;dock.Poll();FinishAnimation(dock,ref now);}
        static void FinishAnimation(EdgeDockController dock,ref long now){now+=70;dock.Poll();now+=80;dock.Poll();}
        static Button CloseButton(ModernForm form){foreach(Control control in form.Caption.Controls)if(control is Button&&control.AccessibleName=="关闭窗口")return (Button)control;throw new Exception("Close button missing");}
        static Rectangle Moving(Form form,Rectangle target){
            IntPtr p=Marshal.AllocHGlobal(16);try{Marshal.StructureToPtr(new Rect(target),p,false);SendMessage(form.Handle,0x216,IntPtr.Zero,p);var r=(Rect)Marshal.PtrToStructure(p,typeof(Rect));return Rectangle.FromLTRB(r.L,r.T,r.R,r.B);}finally{Marshal.FreeHGlobal(p);}
        }
        public static int Child(){using(var form=new ChildForm()){Application.Run(form);}return 0;}
        sealed class Runner:Form {
            public Runner(){ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-30000,-30000,10,10);Opacity=0;}
            protected override bool ShowWithoutActivation{get{return true;}}
        }
        sealed class ChildForm:Form {
            public ChildForm(){Text="AppDeck native child check";ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-30000,-30000,320,240);BackColor=Theme.Paper;Controls.Add(new Label{Text="本机嵌入窗口测试\n不连接手机",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=Theme.Font(14),ForeColor=Theme.Ink});}
            protected override bool ShowWithoutActivation{get{return true;}}
        }
        sealed class CheckForm:ModernForm {
            public EdgeDockController DockController;
            public int Activations;
            protected override void OnActivated(EventArgs e){Activations++;base.OnActivated(e);}
            protected override bool ShowWithoutActivation{get{return DockController!=null&&DockController.Revealing||base.ShowWithoutActivation;}}
            public void DrawToBitmapAndSave(string path){using(var b=new Bitmap(Width,Height)){DrawToBitmap(b,new Rectangle(Point.Empty,Size));b.Save(path);}}
        }
        [StructLayout(LayoutKind.Sequential)]struct Rect {
            public int L,T,R,B;public Rect(Rectangle r){L=r.Left;T=r.Top;R=r.Right;B=r.Bottom;}
        }
        [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern bool EnumWindows(Native.EnumProc callback,IntPtr parameter);
        [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    }
}
