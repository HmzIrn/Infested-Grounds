using System.Collections;
using UnityEngine;

/// <summary>Plays weighted, randomly selected environmental screams in the scene.</summary>
public sealed class EnvironmentAudioRandomizer : MonoBehaviour
{
    private static readonly string[] ResourcePaths =
    {
        "InfestedGrounds/Audio/Env_screams_zombie_1",
        "InfestedGrounds/Audio/Env_screams_zombie_2",
        "InfestedGrounds/Audio/Env_screams_zombie_3",
        "InfestedGrounds/Audio/Env_scream_human"
    };

    // Zombie scream 3 is intentionally the rarest environmental scream.
    private static readonly float[] Weights = { 0.35f, 0.35f, 0.05f, 0.25f };

    [SerializeField, Min(1f)] private float minimumDelay = 12f;
    [SerializeField, Min(1f)] private float maximumDelay = 30f;
    [SerializeField, Range(0f, 1f)] private float volume = 0.6f;

    private AudioSource source;
    private AudioClip[] clips;

    private void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.volume = volume;

        clips = new AudioClip[ResourcePaths.Length];
        for (int i = 0; i < clips.Length; i++)
            clips[i] = Resources.Load<AudioClip>(ResourcePaths[i]);
    }

    private void Start()
    {
        StartCoroutine(PlayRandomScreams());
    }

    private IEnumerator PlayRandomScreams()
    {
        yield return new WaitForSeconds(Random.Range(minimumDelay, maximumDelay));
        while (enabled)
        {
            int index = ChooseWeightedIndex();
            if (clips[index] != null)
                source.PlayOneShot(clips[index]);

            yield return new WaitForSeconds(Random.Range(minimumDelay, maximumDelay));
        }
    }

    private static int ChooseWeightedIndex()
    {
        float roll = Random.value;
        for (int i = 0; i < Weights.Length; i++)
        {
            if (roll < Weights[i])
                return i;
            roll -= Weights[i];
        }

        return Weights.Length - 1;
    }
}
