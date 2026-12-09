using System.Collections.Generic;
using UnityEngine;
using DontSayHello.EditorTools.City;

namespace DontSayHello.EditorTools
{
    public enum CityClass { Open, Road, Building, Water, Wall, Ignore }
    public enum BlockStyle { DenseBlocks, AsDrawn }

    /// Settings for turning one donjon "Fantasy Town" PNG into a 3D city. Saved next to the image
    /// (Assets/_Game/Maps/Source/<name>_profile.asset) so a re-import is one click.
    public class CityImportProfile : ScriptableObject
    {
        [System.Serializable]
        public class Swatch { public Color32 color; public CityClass cls; public int count; }

        public Texture2D source;
        [Tooltip("Colour -> class. Filled automatically from the image; change any you disagree with.")]
        public List<Swatch> palette = new List<Swatch>();
        [Tooltip("How far (sum of RGB differences, 0-765) a pixel may be from a palette colour.")]
        public int tolerance = 60;

        [Header("Scale")]
        [Tooltip("Metres per image pixel. 0 = automatic (median block comes out about 'targetBlockSize' wide).")]
        public float metresPerPixel = 0f;
        public float targetBlockSize = 70f;
        [Tooltip("Streets narrower than this (m) are widened by pulling the blocks back.")]
        public float minStreetWidth = 8f;
        [Tooltip("Street width wall to wall incl. both sidewalks (m). Vienna's inner districts: about 8-12. The blocks grow into the road "
               + "(the map isn't scaled); where the drawn street is narrower, nothing changes. 0 = keep the image's widths.")]
        public float streetWidth = 11f;

        [Header("Blocks")]
        public BlockStyle style = BlockStyle.DenseBlocks;
        public float sidewalkWidth = 2.5f;
        [Tooltip("Dense blocks: depth of the building ring around the courtyard.")]
        public float buildingDepth = 12f;
        [Tooltip("Dense blocks: one building per this many metres of street front.")]
        public float buildingWidth = 18f;
        public int floorsMin = 4, floorsMax = 6;
        public float storeyHeight = 3.6f;
        [Range(0f, 1f)] public float alleyChance = 0.45f;
        public float alleyWidth = 3.2f;
        [Range(0f, 1f)] public float cornerPointChance = 0.3f;
        [Range(0, 3)] public int doorwaysPerBlock = 1;

        [Header("Streets")]
        public float lampSpacing = 28f;
        [Tooltip("Margin around the town (m) that is still built (countryside ground).")]
        public float cropMargin = 30f;

        [Header("Walls and water")]
        public float wallHeight = 7f, wallThickness = 2.4f, towerHeight = 10f, waterDepth = 1.4f;

        [Header("Modern Vienna (off = donjon's medieval town: wall, river, plain blocks)")]
        public bool modernVienna = true;
        [Range(0f, 1f)] public float shopChance = 0.6f;
        [Tooltip("Chance a block becomes a high-rise tower.")]
        [Range(0f, 0.5f)] public float highRiseChance = 0.05f;
        [Tooltip("0 = scattered, 1 = all in one modern district.")]
        [Range(0f, 1f)] public float highRiseClustering = 0.7f;
        public int highRiseFloorsMin = 10, highRiseFloorsMax = 25;
        [Tooltip("Chance a block becomes post-war Gemeindebau slabs.")]
        [Range(0f, 0.5f)] public float gemeindebauChance = 0.1f;
        [Tooltip("Stadtbahn viaduct along donjon's wall line.")]
        public float viaductHeight = 7f, viaductWidth = 10f, archSpacing = 9f;
        [Tooltip("Not used any more: arches are open only over the river (the town wall is the edge of the game).")]
        [Range(0f, 1f)] public float openArchChance = 0.35f;
        [Tooltip("Depth of the quay level below the street (m); the water is 1 m below that. You can't go down there (railings + invisible walls).")]
        public float riverDepth = 0.6f;
        [Tooltip("Steps down to the riverside footpath about every this many metres.")]
        public float rampSpacing = 140f;
        [Header("Street details")]
        [Range(0f, 1f)] public float carDensity = 0.18f;
        [Tooltip("Winter vegetation (dead grass tufts, dark bushes) on parks, banks and open ground. 0 = none.")]
        [Range(0f, 3f)] public float vegetationDensity = 1f;
        public int kiosks = 4, maxStreetSigns = 120;
        [Range(0f, 1f)] public float advertisingColumnChance = 0.25f;

        [Header("Cigarette machines (exceptionally rare)")]
        [Min(0)] public int machinesMin = 1;
        [Min(0)] public int machinesMax = 2;
        [Tooltip("Chance the whole city has none (e.g. for small maps).")]
        [Range(0f, 1f)] public float noMachineChance = 0f;
        [Tooltip("Minimum distance between two machines (m).")]
        public float machineSpacing = 400f;

        [Header("Player")]
        [Tooltip("Start / destination in image pixels (x right, y up). (-1,-1) = automatic.")]
        public Vector2 startPixel = new Vector2(-1, -1);
        public Vector2 destinationPixel = new Vector2(-1, -1);

        [Header("First encounter (the corner)")]
        [Tooltip("Where he stands, in image pixels. (-1,-1) = automatic: a street corner on the route, 30-45% of the way, near a park gate and a lamp, out of view until you turn into that street. Set it with the preview's click mode, or drag the 'First Encounter' object in the built scene.")]
        public Vector2 firstEncounterPixel = new Vector2(-1, -1);
        [Tooltip("Automatic spot: part of the route (start -> office) where the corner may be.")]
        [Range(0f, 1f)] public float encounterRouteMin = 0.3f;
        [Range(0f, 1f)] public float encounterRouteMax = 0.45f;

        [Header("Random")]
        public int seed = 1;

        public CityBuildParams ToBuildParams() { var p = this; return new CityBuildParams
        {
            style = p.style, sidewalkWidth = p.sidewalkWidth, buildingDepth = p.buildingDepth, buildingWidth = p.buildingWidth,
            storeyHeight = p.storeyHeight, floorsMin = p.floorsMin, floorsMax = Mathf.Max(p.floorsMin, p.floorsMax), doorwaysPerBlock = p.doorwaysPerBlock,
            seed = p.seed, alleyChance = p.alleyChance, alleyWidth = p.alleyWidth, cornerPointChance = p.cornerPointChance,
            lampSpacing = Mathf.Max(8f, p.lampSpacing), minStreetWidth = p.minStreetWidth, streetWidth = p.streetWidth,
            wallHeight = p.wallHeight, wallThickness = p.wallThickness, towerHeight = p.towerHeight,
            vienna = p.modernVienna, shopChance = p.shopChance, highRiseChance = p.highRiseChance, highRiseClustering = p.highRiseClustering,
            highRiseFloorsMin = p.highRiseFloorsMin, highRiseFloorsMax = Mathf.Max(p.highRiseFloorsMin, p.highRiseFloorsMax), gemeindebauChance = p.gemeindebauChance,
            viaductHeight = p.viaductHeight, viaductWidth = p.viaductWidth, archSpacing = Mathf.Max(4f, p.archSpacing), openArchChance = p.openArchChance,
            riverDepth = Mathf.Max(1.2f, p.riverDepth), rampSpacing = Mathf.Max(30f, p.rampSpacing),
            carDensity = p.carDensity, vegetationDensity = p.vegetationDensity, kiosks = p.kiosks, maxStreetSigns = p.maxStreetSigns, columnChance = p.advertisingColumnChance,
            machinesMin = p.machinesMin, machinesMax = p.machinesMax, noMachineChance = p.noMachineChance, machineSpacing = p.machineSpacing,
            encounterPixel = p.firstEncounterPixel, encounterRouteMin = p.encounterRouteMin, encounterRouteMax = p.encounterRouteMax,
        }; }

    }
}
