using System;
using UnityEngine;


public class OutlineMaterialsManager : SingletonMonoBehavior<OutlineMaterialsManager>
{
    [SerializeField]
    private Material _outlineMaskMaterial = null;
    public Material OutlineMaskMaterial => _outlineMaskMaterial;

    [SerializeField]
    private Material _outlineFillMaterial = null;
    public Material OutlineFillMaterial => _outlineFillMaterial;
}
