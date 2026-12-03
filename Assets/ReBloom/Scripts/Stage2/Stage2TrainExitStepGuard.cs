using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>Limits automatic stepping only around the low Stage 2 train doorways.</summary>
[DefaultExecutionOrder(-10000)]
public sealed class Stage2TrainExitStepGuard : MonoBehaviour
{
    // A mathematical volume, not a physics trigger: it cannot intercept teleport rays.
    [SerializeField] private Vector3 regionCenter = Vector3.zero;
    [SerializeField] private Vector3 regionSize = new Vector3(10f, 5f, 7.5f);

    private sealed class Entry
    {
        public CharacterController controller;
        public float originalStep;
        public bool overridden;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private float nextDiscovery;

    private void OnEnable()
    {
        nextDiscovery = 0f;
    }

    private void Update()
    {
        if (gameObject.scene.name != "Stage2")
        {
            RestoreAll();
            return;
        }

        if (Time.unscaledTime >= nextDiscovery)
        {
            nextDiscovery = Time.unscaledTime + 0.5f;
            foreach (var controller in FindObjectsByType<CharacterController>(
                         FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                // Fusion avatars have their own colliders; only the local XR rig moves here.
                if (controller.GetComponentInParent<HardwareRig>() == null &&
                    controller.GetComponentInParent<XROrigin>() == null)
                    continue;

                bool known = false;
                foreach (var entry in entries)
                    if (entry.controller == controller) { known = true; break; }
                if (!known) entries.Add(new Entry { controller = controller });
            }
        }

        for (int i = entries.Count - 1; i >= 0; --i)
        {
            var entry = entries[i];
            var controller = entry.controller;
            if (controller == null) { entries.RemoveAt(i); continue; }

            Vector3 localCenter = transform.InverseTransformPoint(controller.bounds.center);
            bool inside = controller.enabled && controller.gameObject.activeInHierarchy &&
                          new Bounds(regionCenter, regionSize).Contains(localCenter);
            if (inside)
            {
                if (!entry.overridden)
                {
                    entry.originalStep = controller.stepOffset;
                    entry.overridden = true;
                }
                // Auto-step raises the capsule into the lintel even on the flat train floor.
                // Keep collisions/gravity intact; restore the exact previous setting on exit.
                controller.stepOffset = 0f;
            }
            else Restore(entry);
        }
    }

    private static void Restore(Entry entry)
    {
        if (entry.overridden && entry.controller != null)
            entry.controller.stepOffset = entry.originalStep;
        entry.overridden = false;
    }

    private void RestoreAll()
    {
        foreach (var entry in entries) Restore(entry);
    }

    private void OnDisable() => RestoreAll();
    private void OnDestroy() => RestoreAll();

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(regionCenter, regionSize);
    }
}
