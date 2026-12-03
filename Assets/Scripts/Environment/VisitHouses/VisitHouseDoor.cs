using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

namespace SpaceCasino.VisitHouses
{
    public sealed class VisitHouseDoor : MonoBehaviour
    {
        public string HouseKey;
        public GamePlanetId Planet;
        public bool IsExit;
        public Transform Leaf;
        public Vector3 OpenEuler = new Vector3(0, 105, 0);

        public UniTask AnimateAsync(bool open, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Leaf == null) return UniTask.CompletedTask;
            Leaf.DOKill();
            return Leaf.DOLocalRotate(open ? OpenEuler : Vector3.zero, .25f)
                .SetEase(Ease.OutQuad).SetLink(gameObject)
                .ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cancellationToken: cancellationToken);
        }

        public void SetOpenImmediate(bool open)
        {
            if (Leaf == null) return;
            Leaf.DOKill();
            Leaf.localRotation = open ? Quaternion.Euler(OpenEuler) : Quaternion.identity;
        }

        void OnDisable() => SetOpenImmediate(false);
        void OnDestroy() => SetOpenImmediate(false);
    }
}
