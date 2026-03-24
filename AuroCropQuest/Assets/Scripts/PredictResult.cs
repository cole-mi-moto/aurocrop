using System;

/// <summary>
/// Data model matching the FastAPI /predict endpoint JSON response.
/// Used by JsonUtility for deserialization.
/// </summary>
[Serializable]
public class PredictResult
{
    public bool isPlant;
    public bool isTomato;
    public string developmentStage;
    public bool harvestReady;
    public string healthStatus;
    public int shelfLifeDays;
    public string bestByProduct;
    public string[] recommendations;
    public string pestOrDisease;
    public float confidence;
    public string summary;
    public string ripenessLabel;
}

/// <summary>
/// Wrapper needed because JsonUtility can't deserialize arrays at root level.
/// We won't use this directly - instead we handle the recommendations field manually.
/// </summary>
[Serializable]
public class PredictResultRaw
{
    public bool isPlant;
    public bool isTomato;
    public string developmentStage;
    public bool harvestReady;
    public string healthStatus;
    public int shelfLifeDays;
    public string bestByProduct;
    public string pestOrDisease;
    public float confidence;
    public string summary;
    public string ripenessLabel;
}
