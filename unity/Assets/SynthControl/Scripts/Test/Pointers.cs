using Oculus.Interaction.Input;
using UnityEngine;

namespace SynthControl.Test
{
    /// <summary>
    /// What each side is doing: a fingertip to touch with, and a ray to point with. A hand has both; a
    /// controller has the ray. The only file that uses Meta's SDK.
    /// </summary>
    public class Pointers : MonoBehaviour
    {
        public sealed class Side
        {
            public Vector3? Tip;       // index fingertip, world
            public bool HasRay;
            public Vector3 From, Along; // world
            public bool Held;          // pinching, or trigger pulled
            public string State = "not found";
            internal IHand Hand;
        }

        /// <summary>Left, then right.</summary>
        public readonly Side[] Sides = { new Side(), new Side() };

        OVRCameraRig _rig;
        float _nextSearch;

        public string Status => "Left: " + Sides[0].State + "  |  Right: " + Sides[1].State;

        // Meta's hand rig includes walking, with gravity. Without a floor you fall forever and nothing in
        // the room stays put. Awake comes before its Start, so it never gets to move anything.
        void Awake()
        {
            foreach (var walking in FindObjectsByType<Oculus.Interaction.Locomotion.FirstPersonLocomotor>())
            {
                walking.enabled = false;
                Debug.Log("[SynthControl] Walking switched off on " + walking.name + ".");
            }
        }

        void Update()
        {
            if (Time.unscaledTime >= _nextSearch && (_rig == null || Sides[0].Hand == null || Sides[1].Hand == null))
            {
                _nextSearch = Time.unscaledTime + 1f;
                Find();
            }
            Read(Sides[0], OVRInput.Controller.LTouch);
            Read(Sides[1], OVRInput.Controller.RTouch);
        }

        void Read(Side s, OVRInput.Controller controller)
        {
            s.Tip = null;
            s.HasRay = s.Held = false;
            if (s.Hand != null && s.Hand.IsTrackedDataValid && s.Hand.GetJointPose(HandJointId.HandIndexTip, out Pose tip))
            {
                s.State = "hand";
                s.Tip = tip.position;
                if (s.Hand.GetPointerPose(out Pose point))
                {
                    s.HasRay = true;
                    s.From = point.position;
                    s.Along = point.rotation * Vector3.forward;
                    s.Held = s.Hand.GetIndexFingerIsPinching();
                }
                return;
            }
            if (_rig != null && OVRInput.IsControllerConnected(controller) && OVRInput.GetControllerPositionTracked(controller))
            {
                s.State = "controller";
                var space = _rig.trackingSpace;
                s.HasRay = true;
                s.From = space.TransformPoint(OVRInput.GetLocalControllerPosition(controller));
                s.Along = space.rotation * (OVRInput.GetLocalControllerRotation(controller) * Vector3.forward);
                s.Held = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, controller) > 0.5f;
                return;
            }
            s.State = s.Hand == null ? "no hand in the scene" : "not tracked";
        }

        void Find()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>())
            {
                if (mb is OVRCameraRig rig) _rig = rig;
                if (!(mb is IHand hand) || !mb.isActiveAndEnabled) continue;
                var s = Sides[hand.Handedness == Handedness.Left ? 0 : 1];
                if (s.Hand == null || (mb is Hand && !(s.Hand is Hand))) s.Hand = hand;
            }
        }
    }
}
