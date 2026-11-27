using UnityEngine;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using Newtonsoft.Json;
using System.Diagnostics; // Used to launch and manage the external Python process.
using System.IO;


// Receives marker pose data from an external Python application through UDP.
// This script also maps the received pose data to Unity objects.
public class UDPReceiver : MonoBehaviour
{
    // UDP communication client used to receive data from Python.
    UdpClient client;

    // Background thread dedicated to receiving UDP data.
    Thread receiveThread;


    // Serializable class used to associate a Marker ID with a Unity model.
    [System.Serializable]
    public class MarkerModelMapping
    {
        // The ID of the ArUco Marker tracked by Python.
        public int id;

        // The Unity GameObject controlled by this Marker.
        public GameObject model;

        // Additional position offset applied to the model.
        public Vector3 positionOffset = Vector3.zero;

        // Additional rotation offset applied to the model.
        public Vector3 rotationOffset = Vector3.zero;

        // Records the time when this Marker was last detected.
        [HideInInspector] public float lastSeenTime;

        // Indicates whether the initial reference rotation has been recorded.
        [HideInInspector] public bool hasRef = false;

        // Stores the Marker rotation at the first detection or recalibration.
        [HideInInspector] public Quaternion refEyeRotation = Quaternion.identity;
    }


    // List of Marker IDs and their corresponding Unity models.
    [Header("Marker Model Mappings")]
    public List<MarkerModelMapping> markerModels;


    // Settings related to the virtual cutting plane.
    [Header("Cut Plane Settings")]

    // Marker ID reserved for controlling the cutting plane.
    public int cutPlaneId = 1;

    // Visual GameObject representing the cutting plane.
    public Transform cutPlaneVisual;

    // Offset applied to the clipping plane to avoid visual artifacts.
    public float cutOffset = 0.005f;

    // Additional rotation applied to the cutting plane after calibration.
    public Vector3 planeRestEuler = Vector3.zero;


    // Settings for mapping camera coordinates to Unity coordinates.
    [Header("World Mapping")]

    // Reference to the main camera or camera rig in the Unity scene.
    public Transform mainCamera;

    // Scale factor applied to the position data received from Python.
    public float positionScale = 3.0f;

    // Enables or disables Marker-based model translation.
    public bool followTranslation = true;

    // Enables the simulated eye-view transformation.
    // Keep enabled if the mirrored eye-view coordinate mapping is required.
    public bool simulateEyeView = true;

    // Base position used to place the tracked models and cutting plane.
    public Vector3 anchorPoint = Vector3.zero;

    // Reference distance used to compensate for the camera-to-Marker distance.
    public float referenceMarkerDistance = 0.4f;

    // Trigger used to request recalibration from the Unity Inspector.
    public bool recalibrate = false;


    // Debugging settings.
    [Header("Debug")]

    // Optional manually controlled cutting plane used for debugging.
    public Transform debugPlane;


    // Settings for camera-based clipping.
    [Header("Layered Clipping")]

    // Camera used to render the scene with the clipping plane applied.
    public Camera cutCamera;

    // Name of the Unity layer containing objects that can be clipped.
    public string cuttableLayerName = "Cuttable";


    // Settings for the secondary camera used to display the cut view.
    [Header("Cut View (RenderTexture Output)")]

    // Camera used to render a separate view of the cutting result.
    public Camera cutViewCamera;

    // Distance between the cutting plane and the secondary camera.
    public float viewDistance = 2f;


    // Settings for automatically launching the Python executable.
    [Header("Python One-Click Launch Settings")]

    // Name of the Python executable located in StreamingAssets.
    public string pythonExeName = "detect_aruco_pose.exe";

    // Command-line arguments passed to the Python executable.
    public string pythonArguments =
        "--camera 0 --dict DICT_5X5_50 --marker-length 0.097 --calib calib.npz";


    // Reference to the external Python process.
    private Process pythonProcess;

    // Lock object used to safely exchange data between threads.
    private readonly object dataLock = new object();

    // Stores the most recently received UDP message.
    private string latestData = "";

    // Indicates whether new UDP data is available for Unity's main thread.
    private bool hasNewData = false;

    // Controls the execution of the UDP receiving thread.
    private bool isRunning = true;


    // Indicates whether the cutting plane is currently active.
    private bool cutActive = false;

    // Records the last time the cutting plane Marker was detected.
    private float lastCutSeenTime;

    // Position of the cutting plane in Unity world coordinates.
    private Vector3 planePos;

    // Normal direction of the cutting plane in Unity world coordinates.
    private Vector3 planeNormal;


    // Indicates whether the initial cutting plane reference rotation has been recorded.
    private bool hasPlaneRef = false;

    // Stores the initial rotation of the cutting plane Marker.
    private Quaternion planeRefEyeRotation = Quaternion.identity;


    // Data structure used to deserialize Marker pose data received from Python.
    public class PoseData
    {
        // ArUco Marker ID.
        public int id;

        // 4x4 transformation matrix from the camera coordinate system to the Marker.
        public float[][] T_C_M;
    }


    // Unity initialization method.
    // Called once when the GameObject becomes active.
    void Start()
    {
        // Launch the external Python tracking application.
        LaunchPython();

        // Hide all tracked models until their Markers are detected.
        foreach (var m in markerModels)
            if (m.model != null) m.model.SetActive(false);

        // Hide the cutting plane before it is detected.
        if (cutPlaneVisual != null)
            cutPlaneVisual.gameObject.SetActive(false);

        // Create a background thread for receiving UDP messages.
        receiveThread = new Thread(ReceiveData)
        {
            IsBackground = true
        };

        // Start the UDP receiving thread.
        receiveThread.Start();

        // Retrieve the numerical ID of the clipping layer.
        int layer = LayerMask.NameToLayer(cuttableLayerName);

        // Assign the clipping layer to every tracked model and its children.
        foreach (var m in markerModels)
            if (m.model != null)
                SetLayerRecursive(m.model, layer);

        // Assign the clipping layer to the cutting plane and its children.
        if (cutPlaneVisual != null)
            SetLayerRecursive(cutPlaneVisual.gameObject, layer);
    }


    // Starts the Python executable from the StreamingAssets folder.
    void LaunchPython()
    {
        // Construct the full path of the Python executable.
        string exePath = Path.Combine(
            Application.streamingAssetsPath,
            pythonExeName
        );

        // Check whether the executable exists before attempting to launch it.
        if (!File.Exists(exePath))
        {
            UnityEngine.Debug.LogError(
                "[Error] Python exe not found: " + exePath
            );
            return;
        }

        // Configure how the external Python process will be launched.
        ProcessStartInfo startInfo = new ProcessStartInfo()
        {
            // Path of the executable to launch.
            FileName = exePath,

            // Arguments used to configure the camera and Marker detection.
            Arguments = pythonArguments,

            // Prevent Windows from opening a separate shell.
            UseShellExecute = false,

            // Run the executable without displaying a command window.
            CreateNoWindow = true,

            // Set the working directory to StreamingAssets.
            WorkingDirectory = Application.streamingAssetsPath,

            // Allow Unity to read the Python standard output.
            RedirectStandardOutput = true,

            // Allow Unity to read the Python error output.
            RedirectStandardError = true
        };

        // Set the encoding used by Python when writing console output.
        startInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

        try
        {
            // Start the Python process.
            pythonProcess = Process.Start(startInfo);

            // Forward Python standard output to the Unity Console.
            pythonProcess.OutputDataReceived +=
                (sender, args) =>
                {
                    if (args.Data != null)
                        UnityEngine.Debug.Log("[Python] " + args.Data);
                };

            // Forward Python error output to the Unity Console.
            pythonProcess.ErrorDataReceived +=
                (sender, args) =>
                {
                    if (args.Data != null)
                        UnityEngine.Debug.LogError("[Python Error] " + args.Data);
                };

            // Begin reading standard output asynchronously.
            pythonProcess.BeginOutputReadLine();

            // Begin reading error output asynchronously.
            pythonProcess.BeginErrorReadLine();
        }
        catch (System.Exception e)
        {
            // Display an error if the Python process cannot be launched.
            UnityEngine.Debug.LogError(
                "[Error] Python launch failed: " + e.Message
            );
        }
    }


    // Receives UDP messages from the Python application.
    // This method runs on a background thread, not on Unity's main thread.
    void ReceiveData()
    {
        // Bind the UDP client to port 5005.
        client = new UdpClient(5005);

        // Continue receiving data while the thread is running.
        while (isRunning)
        {
            try
            {
                // Accept UDP packets from any IP address.
                IPEndPoint anyIP = new IPEndPoint(IPAddress.Any, 0);

                // Wait for a UDP packet and receive its contents.
                byte[] data = client.Receive(ref anyIP);

                // Lock the shared data to avoid concurrent access.
                lock (dataLock)
                {
                    // Convert the received bytes into a UTF-8 string.
                    latestData = Encoding.UTF8.GetString(data);

                    // Notify Unity's main thread that new data is available.
                    hasNewData = true;
                }
            }
            catch (System.Exception)
            {
                // Ignore exceptions generated during receiving or shutdown.
            }
        }
    }


    // Resets the reference rotations used for Marker tracking.
    // The next detected Marker will establish a new reference pose.
    public void Recalibrate()
    {
        // Reset the reference rotation of every tracked Marker.
        foreach (var m in markerModels)
            m.hasRef = false;

        // Reset the reference rotation of the cutting plane.
        hasPlaneRef = false;
    }


    // Unity main-thread update method.
    // Processes new UDP data and manages Marker visibility.
    void Update()
    {
        // Check whether recalibration has been requested in the Inspector.
        if (recalibrate)
        {
            // Reset the reference poses.
            Recalibrate();

            // Reset the trigger to prevent repeated recalibration.
            recalibrate = false;
        }

        // Local variable used to temporarily store the received JSON message.
        string json = null;

        // Lock the shared data while retrieving the latest message.
        lock (dataLock)
        {
            // Copy the message if new data is available.
            if (hasNewData)
            {
                // Copy the received data to the main thread.
                json = latestData;

                // Mark the message as processed.
                hasNewData = false;
            }
        }

        // Process the message only if new data was received.
        if (json != null)
        {
            // Convert the JSON string into a list of Marker pose objects.
            var poses = JsonConvert.DeserializeObject<List<PoseData>>(json);

            // Process the poses if deserialization was successful.
            if (poses != null)
                HandlePoses(poses);
        }

        // Retrieve the current Unity time.
        float t = Time.time;

        // Check whether each tracked model has recently been detected.
        foreach (var m in markerModels)
        {
            // Hide a model if it has not been detected for more than 0.3 seconds.
            if (m.model != null &&
                m.model.activeSelf &&
                t - m.lastSeenTime > 0.3f)
            {
                m.model.SetActive(false);
            }
        }

        // Hide the cutting plane if its Marker has not been detected recently.
        if (cutActive && t - lastCutSeenTime > 0.3f)
            SetCutActive(false);
    }


    // Processes all Marker poses contained in the received message.
    void HandlePoses(List<PoseData> poses)
    {
        // Iterate through every Marker pose received from Python.
        foreach (var p in poses)
        {
            // Check whether this Marker is dedicated to the cutting plane.
            if (p.id == cutPlaneId)
            {
                // Update the cutting plane and skip normal model processing.
                UpdateCutPlane(p);
                continue;
            }

            // Find the Unity model associated with this Marker ID.
            var m = markerModels.Find(x => x.id == p.id);

            // Skip the Marker if no mapping or model is assigned.
            if (m == null || m.model == null)
                continue;

            // Update the position and rotation of the corresponding model.
            UpdateModel(m, p);
        }
    }


    // Converts the OpenCV camera-to-Marker matrix into Unity coordinate conventions.
    Matrix4x4 ToUnityMatrix(PoseData pose)
    {
        // Retrieve the transformation matrix received from Python.
        float[][] T = pose.T_C_M;

        // Create a new 4x4 matrix initialized to the identity matrix.
        Matrix4x4 m = Matrix4x4.identity;

        // Convert the rotation and translation components from OpenCV conventions.
        // The sign changes compensate for differences between coordinate systems.
        m.m00 = T[0][0];
        m.m01 = -T[0][1];
        m.m02 = T[0][2];
        m.m03 = T[0][3];

        m.m10 = -T[1][0];
        m.m11 = T[1][1];
        m.m12 = -T[1][2];
        m.m13 = -T[1][3];

        m.m20 = T[2][0];
        m.m21 = -T[2][1];
        m.m22 = T[2][2];
        m.m23 = T[2][3];

        // Return the converted transformation matrix.
        return m;
    }


    // Extracts the position displacement and rotation from the Marker pose.
    // Position and rotation are processed separately to avoid unwanted coupling.
    void ExtractPose(
        PoseData pose,
        out Vector3 delta,
        out Quaternion eyeRot)
    {
        // Convert the received pose matrix into Unity coordinate conventions.
        Matrix4x4 c = ToUnityMatrix(pose);

        // Extract the translation column of the matrix and apply the scale factor.
        Vector3 pos = (Vector3)c.GetColumn(3) * positionScale;

        // Define the reference position used to compensate for camera distance.
        Vector3 refPos = new Vector3(
            0f,
            0f,
            referenceMarkerDistance * positionScale
        );

        // Calculate the displacement relative to the reference position.
        delta = pos - refPos;

        // Extract the rotation from the converted matrix.
        eyeRot = c.rotation;

        // Convert camera coordinates into the simulated eye-view coordinates.
        if (simulateEyeView)
        {
            // Create a 180-degree rotation around the Y-axis.
            Quaternion flip = Quaternion.Euler(0f, 180f, 0f);

            // Apply the same coordinate transformation to the displacement.
            // This mirrors the X and Z directions in the simulated eye-view.
            delta = flip * delta;

            // Transform the rotation into the simulated eye-view coordinate system.
            eyeRot = flip * eyeRot * Quaternion.Inverse(flip);
        }
    }


    // Updates the position and rotation of a model associated with a Marker.
    void UpdateModel(MarkerModelMapping m, PoseData pose)
    {
        // Extract the Marker displacement and rotation.
        ExtractPose(pose, out Vector3 delta, out Quaternion eyeRot);

        // Record the initial Marker rotation when the Marker is first detected.
        if (!m.hasRef)
        {
            // Save the current rotation as the reference orientation.
            m.refEyeRotation = eyeRot;

            // Indicate that the reference rotation has been initialized.
            m.hasRef = true;
        }

        // Calculate the relative rotation between the reference pose and current pose.
        Quaternion localDelta =
            Quaternion.Inverse(m.refEyeRotation) * eyeRot;

        // Define the coordinate mapping between Marker axes and model axes.
        // Marker X -> Model X
        // Marker Y -> Model Z
        // Marker Z -> Model Y
        Quaternion markerToModel = Quaternion.Euler(90f, 0f, 0f);

        // Convert the relative Marker rotation into the model coordinate system.
        Quaternion mappedDelta =
            markerToModel *
            localDelta *
            Quaternion.Inverse(markerToModel);

        // Apply the model's predefined rotation offset.
        Quaternion rot =
            Quaternion.Euler(m.rotationOffset) * mappedDelta;

        // Initialize the model position using the anchor and position offset.
        Vector3 pos = anchorPoint + m.positionOffset;

        // Apply translation only if tracking translation is enabled.
        if (followTranslation)
        {
            // Allow movement along the tabletop's X-axis.
            pos.x += delta.x;

            // Allow movement along the tabletop's Z-axis.
            pos.z += delta.z;

            // Do not modify the Y-axis.
            // The model therefore remains at a fixed height.
        }

        // Enable the model when its Marker is detected.
        m.model.SetActive(true);

        // Apply the calculated position and rotation to the model.
        m.model.transform.SetPositionAndRotation(pos, rot);

        // Record the time when this Marker was last detected.
        m.lastSeenTime = Time.time;
    }


    // Updates the cutting plane using the pose of its dedicated Marker.
    void UpdateCutPlane(PoseData pose)
    {
        // Extract the displacement and rotation of the cutting plane Marker.
        ExtractPose(pose, out Vector3 delta, out Quaternion eyeRot);

        // Record the initial rotation when the cutting plane Marker is first detected.
        if (!hasPlaneRef)
        {
            planeRefEyeRotation = eyeRot;
            hasPlaneRef = true;
        }

        // Calculate the cutting plane rotation relative to its reference orientation.
        // Apply the predefined resting rotation after the relative rotation.
        Quaternion rot =
            eyeRot *
            Quaternion.Inverse(planeRefEyeRotation) *
            Quaternion.Euler(planeRestEuler);

        // Calculate the cutting plane position relative to the anchor point.
        planePos = anchorPoint + delta;

        // Calculate the normal direction of the cutting plane.
        // The plane's forward vector is used as its normal.
        planeNormal = (rot * Vector3.forward).normalized;

        // Update the visual cutting plane if a GameObject is assigned.
        if (cutPlaneVisual != null)
            cutPlaneVisual.SetPositionAndRotation(planePos, rot);

        // Record the time when the cutting plane Marker was last detected.
        lastCutSeenTime = Time.time;

        // Enable the cutting plane and the clipping process.
        SetCutActive(true);
    }


    // Activates or deactivates the cutting plane.
    void SetCutActive(bool active)
    {
        // Update the internal state of the clipping system.
        cutActive = active;

        // Enable or disable the visual cutting plane.
        if (cutPlaneVisual != null)
            cutPlaneVisual.gameObject.SetActive(active);
    }


    // Updates the clipping camera and the secondary cut-view camera.
    void LateUpdate()
    {
        // Use the Debug Plane if one has been assigned.
        if (debugPlane != null)
        {
            // Replace the tracked cutting plane position with the Debug Plane position.
            planePos = debugPlane.position;

            // Replace the tracked cutting plane normal with the Debug Plane forward vector.
            planeNormal = debugPlane.forward;

            // Refresh the last detection time to prevent automatic deactivation.
            lastCutSeenTime = Time.time;

            // Activate the clipping process.
            cutActive = true;

            // Ensure that the Debug Plane is visible.
            if (!debugPlane.gameObject.activeSelf)
                debugPlane.gameObject.SetActive(true);
        }

        // Stop updating if the required camera references are missing.
        if (mainCamera == null || cutCamera == null)
            return;

        // Retrieve the camera component from the main camera hierarchy.
        Camera baseCam = mainCamera.GetComponentInChildren<Camera>();

        // Stop if no camera component can be found.
        if (baseCam == null)
            return;

        // Synchronize the clipping camera position and rotation with the main camera.
        cutCamera.transform.SetPositionAndRotation(
            mainCamera.position,
            mainCamera.rotation
        );

        // Copy the field of view from the main camera.
        cutCamera.fieldOfView = baseCam.fieldOfView;

        // Copy the near clipping distance.
        cutCamera.nearClipPlane = baseCam.nearClipPlane;

        // Copy the far clipping distance.
        cutCamera.farClipPlane = baseCam.farClipPlane;

        // Reset the projection matrix before applying the clipping-plane calculation.
        cutCamera.ResetProjectionMatrix();

        // Skip clipping calculations if the cutting plane is inactive.
        if (!cutActive)
            return;

        // Obtain the transformation matrix from world space to camera space.
        Matrix4x4 w2c = cutCamera.worldToCameraMatrix;

        // Convert the cutting plane position from world space to camera space.
        Vector3 cp = w2c.MultiplyPoint(planePos);

        // Convert the cutting plane normal into camera space.
        Vector3 cn = w2c.MultiplyVector(planeNormal).normalized;

        // Ensure the normal points toward the correct side of the camera-space plane.
        if (Vector3.Dot(cn, cp) < 0)
            cn = -cn;

        // Stop if the cutting plane is behind or too close to the camera.
        if (-cp.z < cutCamera.nearClipPlane)
            return;

        // Apply a small offset to the plane to reduce clipping artifacts.
        cp -= cn * cutOffset;

        // Construct the clipping plane equation in camera space.
        Vector4 clipPlane = new Vector4(
            cn.x,
            cn.y,
            cn.z,
            -Vector3.Dot(cn, cp)
        );

        // Apply an oblique projection matrix to clip the scene against the plane.
        cutCamera.projectionMatrix =
            cutCamera.CalculateObliqueMatrix(clipPlane);


        // Update the secondary camera used to display the cut view.
        if (cutViewCamera != null)
        {
            // Reset the secondary camera projection matrix.
            cutViewCamera.ResetProjectionMatrix();

            // Set the field of view of the secondary camera.
            cutViewCamera.fieldOfView = 60f;

            // Initialize the target position.
            Vector3 targetCenter = Vector3.zero;

            // Search for the first active tracked model.
            foreach (var m in markerModels)
            {
                // Check whether a model exists and is currently visible.
                if (m.model != null && m.model.activeSelf)
                {
                    // Use the model position as the target center.
                    targetCenter = m.model.transform.position;

                    // Stop searching after finding the first active model.
                    break;
                }
            }

            // Use the cutting plane normal as the initial viewing direction.
            Vector3 viewDir = planeNormal;

            // Reverse the viewing direction if it points away from the target.
            if (Vector3.Dot(viewDir, targetCenter - planePos) < 0)
                viewDir = -viewDir;

            // Position the secondary camera at a fixed distance from the cutting plane.
            cutViewCamera.transform.position =
                planePos + viewDir * viewDistance;

            // Orient the secondary camera toward the target center.
            cutViewCamera.transform.rotation =
                Quaternion.LookRotation(
                    targetCenter - cutViewCamera.transform.position
                );
        }
    }


    // Called when the Unity application is closing.
    void OnApplicationQuit()
    {
        // Check whether the Python process is still running.
        if (pythonProcess != null && !pythonProcess.HasExited)
        {
            try
            {
                // Terminate the Python process when Unity exits.
                pythonProcess.Kill();
            }
            catch
            {
                // Ignore errors that may occur during process termination.
            }
        }

        // Stop the UDP receiving thread.
        isRunning = false;

        // Close the UDP client to release the socket.
        if (client != null)
            client.Close();
    }


    // Recursively assigns a Unity layer to a GameObject and all its children.
    static void SetLayerRecursive(GameObject go, int layer)
    {
        // Retrieve every Transform in the hierarchy, including inactive children.
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            // Assign the specified layer to each GameObject.
            t.gameObject.layer = layer;
        }
    }
}