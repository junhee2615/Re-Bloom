using System;
using System.Collections.Generic;
using UnityEngine;

namespace ReBloom.Cutscenes
{
    public enum CutscenePreviewKind { Restricted, WaterCore, PlantCore, LocalPresentation }

    [Serializable]
    public sealed class CutsceneEntry
    {
        public string id;
        public string mission;
        public string title;
        public Component controller;
        public List<UnityEngine.Object> related = new List<UnityEngine.Object>();
        public CutscenePreviewKind preview;
        [TextArea] public string limitation;
    }

    /// <summary>
    /// Reference-only index. Gameplay continues to call the original controllers directly.
    /// No Update, mission subscription, RPC, or playback code is added to the player build.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReBloom/Cutscene Manager")]
    public sealed class CutsceneManager : MonoBehaviour
    {
        public string stage;
        public List<CutsceneEntry> entries = new List<CutsceneEntry>();
    }
}
