using System.Collections.Generic;
using UnityEngine;

// Stands one character in the menu room for every player in the group (always at least one, for the
// person looking at the menu). New arrivals pop in; people who leave shrink away.
public class MenuLineup : MonoBehaviour
{
    [SerializeField] private GameObject characterPrefab;
    [SerializeField] private RuntimeAnimatorController controller;
    [Tooltip("Where the characters turn to face (the menu camera).")]
    [SerializeField] private Transform faceTarget;
    [SerializeField] private Vector3 firstSlot = new Vector3(2.4f, 0f, 1.8f);
    [SerializeField] private float spacing = 1.25f;
    [SerializeField] private int perRow = 4;
    [SerializeField] private float rowDepth = 1.6f;
    [SerializeField] private float popSeconds = 0.35f;
    [Tooltip("The toony models are small; this makes them stand a bit taller in the menu.")]
    [SerializeField] private float characterScale = 1.7f;

    private readonly List<Transform> slots = new List<Transform>();
    private readonly List<float> size = new List<float>();   // 0..1 pop-in progress

    private void Update()
    {
        int want = Mathf.Max(1, PlayerInfo.All.Count);
        while (slots.Count < want) Spawn();

        for (int i = 0; i < slots.Count; i++)
        {
            float goal = i < want ? 1f : 0f;
            size[i] = Mathf.MoveTowards(size[i], goal, Time.unscaledDeltaTime / popSeconds);
            float eased = size[i] * size[i] * (3f - 2f * size[i]);
            slots[i].localScale = Vector3.one * characterScale * Mathf.Max(0.0001f, eased);
            bool visible = size[i] > 0.001f;
            if (slots[i].gameObject.activeSelf != visible) slots[i].gameObject.SetActive(visible);
        }
    }

    private void Spawn()
    {
        int i = slots.Count;
        int row = i / perRow, col = i % perRow;
        Vector3 local = firstSlot + new Vector3(-col * spacing + (row % 2) * spacing * 0.5f, 0f, row * rowDepth);

        var go = Instantiate(characterPrefab, transform);
        go.name = "Player " + (i + 1);
        go.transform.localPosition = local;
        if (faceTarget != null)
        {
            Vector3 to = faceTarget.position - go.transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.01f) go.transform.rotation = Quaternion.LookRotation(to);
        }
        var anim = go.GetComponentInChildren<Animator>();
        if (anim != null)
        {
            anim.runtimeAnimatorController = controller;
            anim.applyRootMotion = false;
            anim.Update(Random.value * 3f);   // so the characters don't idle in sync
        }
        go.transform.localScale = Vector3.one * 0.0001f;
        slots.Add(go.transform);
        size.Add(0f);
    }
}
