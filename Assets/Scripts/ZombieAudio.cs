using System.Collections;
using UnityEngine;

/// <summary>Plays the sound set configured on an individual zombie prefab.</summary>
public sealed class ZombieAudio : MonoBehaviour
{
    [SerializeField] private string[] soundResourcePaths;
    [SerializeField, Min(0f)] private float minimumDelay = 4f;
    [SerializeField, Min(0f)] private float maximumDelay = 10f;
    [SerializeField, Range(0f, 1f)] private float volume = 0.8f;
    [SerializeField, Min(0f)] private float minDistance = 3f;
    [SerializeField, Min(0f)] private float maxDistance = 25f;

    private AudioSource source;
    private AudioClip[] clips;

    private void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.volume = volume;
        source.minDistance = minDistance;
        source.maxDistance = maxDistance;

        clips = new AudioClip[soundResourcePaths == null ? 0 : soundResourcePaths.Length];
        for (int i = 0; i < clips.Length; i++)
            clips[i] = Resources.Load<AudioClip>(soundResourcePaths[i]);
    }

    private void Start()
    {
        if (clips.Length > 0)
            StartCoroutine(PlaySounds());
    }

    private IEnumerator PlaySounds()
    {
        yield return new WaitForSeconds(Random.Range(minimumDelay, maximumDelay));
        while (enabled && clips.Length > 0)
        {
            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip != null)
                source.PlayOneShot(clip);

            yield return new WaitForSeconds(Random.Range(minimumDelay, maximumDelay));
        }
    }
}
