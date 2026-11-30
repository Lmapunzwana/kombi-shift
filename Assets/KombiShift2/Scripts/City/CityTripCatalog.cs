using System;
using System.Linq;
using UnityEngine;
using KombiShift2.Gameplay;
namespace KombiShift2.City
{
    [Serializable] public sealed class CityTripDefinition
    {
        public string id,origin,destination,description;
        // Through routes name the suburb they pass on the way ("CBD → Glen View via Highfield").
        public string via;public int viaNode=-1;
        public string Label=>origin+" → "+destination+(string.IsNullOrEmpty(via)?"":" via "+via);
        public int originNode,destinationNode,expectedPassengers=12,difficulty=1;
        public float baseFare=1f,perKilometre=.3f,peakMultiplier=1.25f,minFare=1f,maxFare=5f;
        // The city is a scaled-down Harare: one game metre stands for this many real metres.
        public float realMetresPerMetre=1f;
        public float realKilometres;
        public int[] stopNodes;
        public int Demand(KombiStage stage)=>Mathf.RoundToInt(expectedPassengers*(stage==KombiStage.RushHour?4f/3f:1f));
        public float RealKilometres(float gameMetres)=>Mathf.Max(0,gameMetres)*Mathf.Max(1f,realMetresPerMetre)/1000f;
        public float Fare(float metres,KombiStage stage)=>Mathf.Round(Mathf.Clamp((baseFare+RealKilometres(metres)*perKilometre)*(stage==KombiStage.RushHour?peakMultiplier:1f),minFare,maxFare)*100f)/100f;
    }
    [Serializable] public sealed class CityTripCatalog
    {
        public string hub="CBD";
        public CityTripDefinition[] trips;
        static CityTripCatalog cached;static string cachedText;
        public static CityTripCatalog Load()
        {var text=Resources.Load<TextAsset>("CityTrips");string content=text!=null?text.text:null;if(cached==null||cachedText!=content){cachedText=content;cached=content!=null?JsonUtility.FromJson<CityTripCatalog>(content):new CityTripCatalog{trips=Array.Empty<CityTripDefinition>()};}return cached;}
        // Kombis run from where the last trip ended: town to suburb, suburb back to town, or a hop to a neighbouring suburb.
        public CityTripDefinition[] From(string location)=>(trips??Array.Empty<CityTripDefinition>()).Where(t=>t.origin==location).ToArray();
    }
    public static class CityTripSelection
    {
        const string LocationKey="KombiShift2.Location";
        public static CityTripDefinition Selected;
        public static float Distance;
        public static int DeliveryTarget=>Selected==null?0:Mathf.Min(Selected.expectedPassengers,KombiChallenge.Selected==KombiStage.Morning?4:6);
        // Where the player's kombi is parked between trips. Unknown or stale places fall back to the CBD rank.
        public static string CurrentLocation
        {
            get
            {
                var catalog=CityTripCatalog.Load();string hub=string.IsNullOrEmpty(catalog.hub)?"CBD":catalog.hub;
                string saved=PlayerPrefs.GetString(LocationKey,hub);
                return catalog.From(saved).Length>0?saved:hub;
            }
            set{PlayerPrefs.SetString(LocationKey,value);PlayerPrefs.Save();}
        }
    }
}
