using UnityEngine;

/// Put on the player (XR Origin). Holds the current run's score, the saved best, and the head the NPC aims at.
public class PlayerRef : MonoBehaviour
{
    const string HighScoreKey = "PlayerRef.HighScore";
    const string BestRoundsKey = "PlayerRef.BestRounds";
    const string BestTimeKey = "PlayerRef.BestTime";

    [Tooltip("What the NPC aims at. Defaults to Camera.main.")]
    public Transform head;

    public int Score { get; private set; }
    public int RoundsCleared { get; private set; }
    public int HighScore { get; private set; }
    public int BestRounds { get; private set; }
    public float BestTime { get; private set; }
    public float CurrentRunTime { get; private set; }
    public bool IsDead { get; private set; }

    float _runStartTime;

    public Transform Head => head != null ? head : (Camera.main != null ? Camera.main.transform : transform);

    void Awake()
    {
        HighScore = PlayerPrefs.GetInt(HighScoreKey, 0);
        BestRounds = PlayerPrefs.GetInt(BestRoundsKey, 0);
        BestTime = PlayerPrefs.GetFloat(BestTimeKey, 0f);
    }

    public void ResetRun()
    {
        Score = 0;
        RoundsCleared = 0;
        IsDead = false;
        _runStartTime = Time.time;
    }

    public void AddScore(int points) => Score = Mathf.Max(0, Score + points);

    public void UpdateRunTime() => CurrentRunTime = Time.time - _runStartTime;

    /// Saves the run. Returns true if it is a new high score.
    public bool EndRun(int roundsCleared)
    {
        RoundsCleared = roundsCleared;
        CurrentRunTime = Time.time - _runStartTime;
        bool newBest = Score > HighScore;
        if (newBest) { HighScore = Score; PlayerPrefs.SetInt(HighScoreKey, HighScore); }
        if (roundsCleared > BestRounds) { BestRounds = roundsCleared; PlayerPrefs.SetInt(BestRoundsKey, BestRounds); }
        if (BestTime == 0f || CurrentRunTime < BestTime) { BestTime = CurrentRunTime; PlayerPrefs.SetFloat(BestTimeKey, BestTime); }
        PlayerPrefs.Save();
        return newBest;
    }

    public void Kill() => IsDead = true;
}
