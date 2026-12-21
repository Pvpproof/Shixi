using System;
using System.Globalization;
using System.Threading.Tasks;

namespace Shixi {
    // The UI thread owns all state and preference writes. Only the signed
    // manifest request runs on a worker, with no access to a download offer.
    internal sealed class AutomaticUpdates {
        readonly Preferences prefs;
        readonly bool supported;
        readonly Func<UpdateOffer> check;
        readonly Func<DateTime> localTime;
        string skipDay;
        volatile int revision;
        bool running;

        internal AutomaticUpdates(Preferences prefs,string publicKey,Func<UpdateOffer> check=null,Func<DateTime> localTime=null){
            this.prefs=prefs;
#if PREVIEW || SMOKE
            supported=false;
#else
            supported=!String.IsNullOrWhiteSpace(publicKey);
#endif
            // Never address a custom server from the automatic path.
            this.check=check??(()=>new UpdateClient(Preferences.OfficialFeed,publicKey,Program.Version).Check());
            this.localTime=localTime??(()=>DateTime.Now);
        }

        internal bool Enabled {get{return supported&&!prefs.ReadFailed&&prefs.AutoUpdate&&prefs.Feed==Preferences.OfficialFeed;}}
        string Today(){return localTime().ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
        internal void Invalidate(){revision++;}
        // Saving an address or enabling this setting is not a request to connect.
        // An explicit check also takes precedence over a pending automatic one.
        internal void DeferToday(){Invalidate();skipDay=Today();}

        internal async Task<string> CheckAsync(){
            if(!Enabled||running)return null;
            var day=Today();
            if(skipDay==day||prefs.LastAutoUpdateDay==day)return null;
            skipDay=day;
            var prior=prefs.LastAutoUpdateDay;
            prefs.LastAutoUpdateDay=day;
            // Reserve before the request, including failures and app restarts.
            try{prefs.Save();}
            catch(Exception){prefs.LastAutoUpdateDay=prior;return null;}

            int ticket=revision;
            running=true;
            try{
                var result=await Task.Run(()=>ticket==revision?check():null);
                return result!=null&&ticket==revision&&Enabled&&Today()==day?result.Version:null;
            }catch(Exception){return null;} // Only a user-initiated check should surface an error.
            finally{running=false;}
        }
    }
}
