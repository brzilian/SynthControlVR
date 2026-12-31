using System.Collections.Generic;
using Oculus.Interaction.Input;
using UnityEngine;

namespace SynthControl.Test
{
    /// <summary>Index fingertips from the Meta Interaction SDK's hands. The only file that uses that SDK.</summary>
    public class HandTips : MonoBehaviour
    {
        readonly IHand[] _hands = new IHand[2];
        float _nextSearch;

        /// <summary>Left, then right. Null when that hand isn't tracked.</summary>
        public readonly Vector3?[] Tips = new Vector3?[2];

        void Update()
        {
            if ((_hands[0] == null || _hands[1] == null) && Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 1f;
                Find();
            }
            for (int i = 0; i < 2; i++)
                Tips[i] = _hands[i] != null && _hands[i].IsTrackedDataValid && _hands[i].GetJointPose(HandJointId.HandIndexTip, out Pose pose)
                    ? pose.position : (Vector3?)null;
        }

        void Find()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>())
            {
                if (!(mb is IHand hand) || !mb.isActiveAndEnabled) continue;
                int i = hand.Handedness == Handedness.Left ? 0 : 1;
                if (_hands[i] == null || (mb is Hand && !(_hands[i] is Hand))) _hands[i] = hand;
            }
        }
    }
}
