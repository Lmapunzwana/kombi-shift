using System.Collections;
using KombiShift2.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KombiShift2.UI
{
    public sealed class KombiMainMenu : MonoBehaviour
    {
        const float H=900;
        Texture2D pixel;Font displayFont,bodyFont;
        GUIStyle logo,section,body,cardTitle,cardDetail,tiny;
        AudioSource audioSource;AudioClip hoverClip,clickClip;
        readonly float[] highlights=new float[4];
        int selected=-1;Vector3 lastMouse;float enterTime,transition,volume,sensitivity,cameraDistance,musicVolume,hudScale;
        KombiTripMarket market;
        bool settings,controls,starting;int lastSound=-1;
        readonly string[] titles={"PLAY","HOW TO PLAY","SETTINGS","QUIT"};
        readonly string[] details={"CHOOSE A CITY ROUTE","KEYBOARD + MOUSE","AUDIO + CAMERA"};
        public int SelectedItem=>selected;
        public bool Starting=>starting;
        public bool SettingsOpen=>settings;
        public bool ControlsOpen=>controls;
        public float TransitionProgress=>transition;
        public void ClosePanel(){settings=controls=false;}
        public float Highlight(int index)=>highlights[index];
        public static Rect CardRect(int index,float width)=>new(58+index*320,H-226,304,112);

        public static bool OpenMarketOnLoad;
        float loadProgress;
        // One relevant tip per load, about the rules that decide a win.
        static readonly string[] Tips={
            "The first kombi at the rank loads first. Race for it from the start line.",
            "Every pickup adds 3 seconds to the clock and every drop-off adds 8. Keep moving.",
            "Stop in the kerb lane inside the bay, below 2 km/h, to load or drop passengers.",
            "A rival loading at the stop? Pull up beside it: you can load double-parked.",
            "Leaving people at the stops costs stars. Clear every queue for 2 or 3 stars.",
            "Win a route to unlock the next one. A loss replays the same route.",
            "Listen for the bell: a passenger wants the next stop.",
            "Slow down for potholes: deep ones damage the kombi, and a written-off kombi loses the trip.",
            "Press F for the rear-view mirror, Z for hazards and H for the horn."};
        float shownProgress;int tipIndex;
        void Start(){if(!OpenMarketOnLoad)return;OpenMarketOnLoad=false;Activate(0);}
        void Awake()
        {
            Time.timeScale=1;Cursor.visible=true;Cursor.lockState=CursorLockMode.None;
            enterTime=Time.unscaledTime;lastMouse=Input.mousePosition;
            displayFont=Resources.Load<Font>("Fonts/BarlowCondensed-ExtraBoldItalic");bodyFont=Resources.Load<Font>("Fonts/BarlowCondensed-SemiBold");
            pixel=new Texture2D(1,1);pixel.SetPixel(0,0,Color.white);pixel.Apply();
            audioSource=gameObject.AddComponent<AudioSource>();audioSource.spatialBlend=0;audioSource.playOnAwake=false;
            hoverClip=Sound("Menu focus",720f,.045f);clickClip=Sound("Menu select",300f,.11f);
            volume=PlayerPrefs.GetFloat("KombiShift.MasterVolume",.8f);AudioListener.volume=volume;
            musicVolume=PlayerPrefs.GetFloat("KombiShift.MusicVolume",.8f);hudScale=KombiHudScale.User;sensitivity=PlayerPrefs.GetFloat("Kombi.CameraSensitivity",1.6f);cameraDistance=PlayerPrefs.GetFloat("Kombi.CameraDistance",7.6f);selected=0;
        }
        void Update()
        {
            float step=Time.unscaledDeltaTime;
            for(int i=0;i<4;i++)highlights[i]=Mathf.MoveTowards(highlights[i],selected==i&&!settings&&!controls?1:0,step*7f);
            if(starting || (market!=null&&market.IsOpen))return;
            if(KombiInput.BackPressed){if(settings)SaveSettings();settings=controls=false;return;}
            if(settings||controls)return;
            int move=KombiInput.NavigateHorizontal+KombiInput.NavigateVertical;
            if(move>0)Focus((Mathf.Max(0,selected)+1)%4);else if(move<0)Focus((Mathf.Max(0,selected)+3)%4);
            if(KombiInput.ConfirmPressed)Activate(selected<0?0:selected);
        }
        public void Focus(int index)
        {
            if(index==selected)return;selected=index;
            if(index>=0&&lastSound!=index){audioSource.PlayOneShot(hoverClip,.16f);lastSound=index;}
        }
        public void Activate(int index)
        {
            if(starting)return;audioSource.PlayOneShot(clickClip,.3f);
            if(index==0)
            {
                if(market==null){market=gameObject.AddComponent<KombiTripMarket>();market.StartRequested+=()=>StartCoroutine(StartShift());}
                market.Open();
            }
            else if(index==1)controls=true;
            else if(index==2)settings=true;
            else Quit();
        }
        IEnumerator StartShift()
        {
            starting=true;transition=1f;tipIndex=Random.Range(0,Tips.Length);shownProgress=0f;
            KombiShift2.Gameplay.KombiShiftGameDirector.LoadRequestedAt=Time.realtimeSinceStartup;
            // Load at full speed behind the loading screen (Unity's default background priority only gives
            // scene setup a few milliseconds per frame, which made loading take most of a minute).
            Application.backgroundLoadingPriority=ThreadPriority.High;
            var load=SceneManager.LoadSceneAsync("KombiShift_FirstShift");
            // Steady progress: the shown bar eases towards the real value instead of jumping.
            while(!load.isDone){loadProgress=Mathf.Clamp01(load.progress/.9f);shownProgress=Mathf.MoveTowards(shownProgress,loadProgress,Time.unscaledDeltaTime*.6f);yield return null;}
        }
        // Main menu: the title, one line, and a plain vertical list over the live kombi. Nothing else.
        void OnGUI()
        {
            if(market!=null&&market.IsOpen)return;
            Styles();
            var previous=KombiUI.Begin(out float w,out float h);
            if(starting){DrawLoading(w,h);GUI.matrix=previous;return;}
            // A soft dark band on the left keeps the text readable over the scene.
            KombiUI.Fill(new Rect(0,0,560,h),new Color(.01f,.018f,.022f,.62f));
            Text(new Rect(64,70,600,132),"KOMBI",logo,KombiUI.Chalk);
            Text(new Rect(64,172,600,132),"SHIFT",logo,KombiUI.Amber);
            Text(new Rect(70,318,440,32),"Be first at the rank.",section,new Color(1f,1f,1f,.8f));
            if(!settings&&!controls)
            {
                bool pointerMoved=(Input.mousePosition-lastMouse).sqrMagnitude>.1f;lastMouse=Input.mousePosition;
                for(int i=0;i<4;i++)
                {
                    Rect row=new(48,420+i*64,420,56);
                    if(pointerMoved&&row.Contains(Event.current.mousePosition))Focus(i);
                    if(KombiUI.MenuRow(row,titles[i],selected==i)){Focus(i);Activate(i);}
                }
                KombiUI.Label(new Rect(70,h-56,600,24),KombiInput.GamepadConnected?"A  SELECT      B  BACK":"ENTER  SELECT      ESC  BACK",KombiUI.Small,KombiUI.Muted);
            }
            else Modal(w,h);
            GUI.matrix=previous;GUI.color=Color.white;
        }
        // Loading: dark screen, the route in large type, one tip, and a thin steady bar along the bottom.
        void DrawLoading(float w,float h)
        {
            KombiUI.Fill(new Rect(0,0,w,h),new Color(.015f,.024f,.029f,1f));
            var trip=KombiShift2.City.CityTripSelection.Selected;
            KombiUI.Label(new Rect(80,h-260,w-160,26),"NEXT TRIP",KombiUI.Heading,KombiUI.Amber);
            Text(new Rect(76,h-232,w-160,90),trip!=null?trip.Label.ToUpperInvariant():"STARTING YOUR SHIFT",cardTitle,KombiUI.Chalk);
            KombiUI.Label(new Rect(80,h-150,w-160,30),Tips[tipIndex],KombiUI.Body,KombiUI.Muted);
            // Scene load is the first 80%; the last 20% is the city setup after the scene opens.
            float bar=shownProgress*.8f;
            KombiUI.Bar(new Rect(80,h-80,w-160,3),bar);
            KombiUI.Label(new Rect(80,h-70,w-160,24),shownProgress<.99f?"LOADING":"PREPARING ROADS AND RIVALS",KombiUI.Small,KombiUI.Muted);
        }
        void DrawCard(int index,Rect rect)
        {
            float t=highlights[index];rect.y-=t*7;
            DrawCardBackground(index,rect,t);
            bool hover=rect.Contains(Event.current.mousePosition);
            if(hover&&Event.current.type==EventType.MouseDown&&Event.current.button==0){Focus(index);Activate(index);Event.current.Use();}
            Text(new Rect(rect.x+20,rect.y+10,250,20),"0"+(index+1)+"  /  "+(index==0?"DRIVE":index==1?"LEARN":"TUNE"),tiny,Color.Lerp(new Color(.61f,.71f,.72f),new Color(.18f,.20f,.16f),t));
            Text(new Rect(rect.x+18,rect.y+34,270,42),titles[index],cardTitle,Color.Lerp(Color.white,new Color(.05f,.085f,.09f),t));
            Text(new Rect(rect.x+20,rect.y+82,270,21),(index==0 ? KombiChallenge.Name(KombiChallenge.Selected)+"  /  AT "+KombiShift2.City.CityTripSelection.CurrentLocation.ToUpperInvariant() : details[index]),cardDetail,Color.Lerp(new Color(.70f,.78f,.79f),new Color(.2f,.25f,.22f),t));
        }
        void DrawCardBackground(int index,Rect rect,float amount)
        {
            Fill(rect,Color.Lerp(new Color(.035f,.058f,.067f,.97f),new Color(.97f,.70f,.30f,1),amount));
            Fill(new Rect(rect.x,rect.y,4,rect.height),index==0||amount>.1f?new Color(.98f,.68f,.24f):new Color(.22f,.34f,.36f));
            Fill(new Rect(rect.x+20,rect.yMax-2,Mathf.Lerp(20,rect.width-40,amount),2),new Color(.98f,.68f,.24f));
        }
        void Modal(float w,float h)
        {
            Fill(new Rect(0,0,w,h),new Color(.01f,.02f,.025f,.85f));
            Rect panel=new(w*.5f-320,h*.5f-290,640,580);Fill(panel,new Color(.04f,.065f,.076f));
            Fill(new Rect(panel.x,panel.y,640,4),new Color(.96f,.66f,.22f));
            Text(new Rect(panel.x+34,panel.y+26,560,54),settings?"SETTINGS":"HOW TO PLAY",cardTitle,Color.white);
            if(settings)
            {
                Slider(panel,92,"MASTER VOLUME",ref volume,0,1);AudioListener.volume=volume;
                Slider(panel,160,"MUSIC VOLUME",ref musicVolume,0,1);
                Slider(panel,228,"MOUSE / STICK SENSITIVITY",ref sensitivity,.5f,3f);
                Slider(panel,296,"CHASE DISTANCE",ref cameraDistance,4.5f,12f);
                Slider(panel,364,"HUD SIZE",ref hudScale,.75f,1.5f);
                // Display options apply immediately.
                float bw=180,by=panel.y+446;
                var names=QualitySettings.names;int quality=QualitySettings.GetQualityLevel();
                if(names.Length>0&&GUI.Button(new Rect(panel.x+34,by,bw,34),"QUALITY: "+names[quality].ToUpperInvariant(),tiny))QualitySettings.SetQualityLevel((quality+1)%names.Length,true);
                if(GUI.Button(new Rect(panel.x+34+bw+16,by,bw,34),Screen.fullScreen?"FULLSCREEN: ON":"FULLSCREEN: OFF",tiny))Screen.fullScreen=!Screen.fullScreen;
                if(GUI.Button(new Rect(panel.x+34+(bw+16)*2,by,bw,34),QualitySettings.vSyncCount>0?"VSYNC: ON":"VSYNC: OFF",tiny))QualitySettings.vSyncCount=QualitySettings.vSyncCount>0?0:1;
            }
            else
            {
                Text(new Rect(panel.x+34,panel.y+92,575,420),
                    "DRIVE      W / S  throttle and brake,  A / D  steer\n"+
                    "STOP       SPACE  handbrake.  Stop in the kerb lane under 2 km/h to load and drop\n"+
                    "CAMERA   C  change view,  F  mirror,  ESC  pause\n\n"+
                    "WIN        Reach the terminal in time with your target delivered\n"+
                    "CLOCK    +3 s for every pickup,  +8 s for every drop-off\n"+
                    "STARS    Carry more and leave nobody behind\n"+
                    "ROUTES  Win a route to open the next one",body,new Color(.9f,.93f,.92f));
            }
            Rect back=new(panel.x+34,panel.yMax-62,240,44);
            if(KombiUI.Button(back,settings?"Save":"Back",true))
            {
                if(settings)SaveSettings();
                audioSource.PlayOneShot(clickClip,.25f);settings=controls=false;
            }
        }
        void SaveSettings()
        {
            PlayerPrefs.SetFloat("KombiShift.MasterVolume",volume);PlayerPrefs.SetFloat("KombiShift.MusicVolume",musicVolume);
            PlayerPrefs.SetFloat("Kombi.CameraSensitivity",sensitivity);PlayerPrefs.SetFloat("Kombi.CameraDistance",cameraDistance);
            PlayerPrefs.SetFloat(KombiHudScale.PreferenceKey,hudScale);PlayerPrefs.Save();
            var music=FindAnyObjectByType<MusicManager>();if(music!=null)music.SetVolume(musicVolume);
        }
        void Slider(Rect p,float y,string name,ref float value,float min,float max)
        {
            Text(new Rect(p.x+34,p.y+y,500,30),name+"   "+(max==1?Mathf.RoundToInt(value*100)+"%":value.ToString("0.0")),tiny,new Color(.8f,.87f,.85f));
            value=GUI.HorizontalSlider(new Rect(p.x+34,p.y+y+40,570,28),value,min,max);
        }
        void Styles()
        {
            if(logo!=null)return;
            logo=Style(displayFont,132);section=Style(bodyFont,27);body=Style(bodyFont,20);cardTitle=Style(displayFont,38);cardDetail=Style(bodyFont,17);tiny=Style(bodyFont,20);
        }
        static GUIStyle Style(Font font,int size){var style=new GUIStyle(GUI.skin.label){font=font,fontSize=size,wordWrap=false};style.normal.textColor=Color.white;return style;}
        void Text(Rect rect,string value,GUIStyle style,Color color){if(style==section||style==tiny||style==cardDetail)rect.height=Mathf.Max(rect.height,style.lineHeight+4f);GUI.color=color;GUI.Label(rect,value,style);GUI.color=Color.white;}
        void Fill(Rect rect,Color color){GUI.color=color;GUI.DrawTexture(rect,pixel);GUI.color=Color.white;}
        static AudioClip Sound(string name,float frequency,float duration)
        {
            int count=(int)(22050*duration);var values=new float[count];
            for(int i=0;i<count;i++){float t=i/22050f;values[i]=Mathf.Sin(t*frequency*Mathf.PI*2)*Mathf.Exp(-t/duration*8f)*.24f;}
            var clip=AudioClip.Create(name,count,1,22050,false);clip.SetData(values,0);return clip;
        }
        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying=false;
#else
            Application.Quit();
#endif
        }
        void OnDestroy(){if(pixel!=null)Destroy(pixel);if(hoverClip!=null)Destroy(hoverClip);if(clickClip!=null)Destroy(clickClip);}
    }
}
