using UnityEngine;

public class QuestPcaPermissionOnce : MonoBehaviour
{
    private static bool s_requested = false;

    private void Start()
    {
        if (s_requested) return;
        s_requested = true;

        OVRPermissionsRequester.Request(new[]
        {
            OVRPermissionsRequester.Permission.Scene,
            OVRPermissionsRequester.Permission.PassthroughCameraAccess
        });

        Debug.Log("[GrayDataset] Permission request sent.");
    }
}