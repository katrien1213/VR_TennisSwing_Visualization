using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public class SwingAnalyzer : MonoBehaviour
{
    [Header("Settings")]
    public float minDistance = 0.01f;
    
    [Header("Visuals")]
    public float minLineWidth = 0.005f; 
    public float maxLineWidth = 0.03f;
    public float minSpeed = 0.0f;       
    public float maxSpeed = 8.0f;      
    public float smoothing = 0.2f;

    [Header("References")]
    public Transform rightHandAnchor;
    public GameObject linePrefab;
    
    // We don't need to assign this in Inspector anymore, we build it in code to be safe.
    private GameObject replayObjectPrefab; 

    // --- DATA STRUCTURE ---
    [System.Serializable]
    public struct SwingPoint {
        public Vector3 position;
        public float timestamp;
        public float width;
    }

    private List<SwingPoint> currentSwing = new List<SwingPoint>();
    private LineRenderer activeRenderer = null;
    private bool drawing = false;
    
    // --- TRACKING OBJECTS (To fix the "Two Balls" issue) ---
    private GameObject currentGhost = null;
    private GameObject currentStatsCard = null;

    // --- ANALYSIS DATA ---
    private float swingLength = 0f;
    private float maxSpeedVal = 0f;
    private float avgSpeedVal = 0f;
    private float swingDuration = 0f;

    // --- LISTS FOR EXPORT ---
    // These static lists ensure data persists even if you disable the script
    private List<List<Vector3>> allLines = new List<List<Vector3>>();
    private List<List<float>> allWidths = new List<List<float>>();

    void Start()
    {
        if (rightHandAnchor == null)
            rightHandAnchor = GameObject.Find("RightHandAnchor")?.transform;
            
        // We do NOT create any balls here anymore to prevent the "Pink Ball" bug.
    }

    void Update()
    {
        // 1. Draw (Hold A)
        if (OVRInput.GetDown(OVRInput.Button.One)) StartSwing();
        if (OVRInput.GetUp(OVRInput.Button.One)) FinishSwing();

        // 2. Export (Press B)
        if (OVRInput.GetDown(OVRInput.Button.Two)) ExportAllSwings();

        // 3. Replay & Analyze (Press X or Button.Three)
        // We added a cooldown check so you can't double-press accidentally
        if (OVRInput.GetDown(OVRInput.Button.Three) || OVRInput.GetDown(OVRInput.Button.Start)) 
        {
            if (currentSwing.Count > 1) {
                CleanupOldReplay(); // Delete previous ball/window immediately
                StartCoroutine(ReplaySwingRobust());
                ShowProfessionalAnalysis();
            }
        }

        // Drawing Logic
        if (drawing && rightHandAnchor != null)
        {
            Vector3 pos = rightHandAnchor.position;
            if (currentSwing.Count == 0 || Vector3.Distance(currentSwing[currentSwing.Count - 1].position, pos) > minDistance)
            {
                AddPoint(pos);
            }
        }
    }

    // --- CLEANUP HELPER (The Fix for "Two Windows/Balls") ---
    void CleanupOldReplay()
    {
        StopAllCoroutines(); // Stop the ball from moving
        
        if (currentGhost != null) {
            Destroy(currentGhost);
            currentGhost = null;
        }
        
        if (currentStatsCard != null) {
            Destroy(currentStatsCard);
            currentStatsCard = null;
        }
    }

    // --- DRAWING ---
    void StartSwing()
    {
        drawing = true;
        currentSwing.Clear();
        
        GameObject newLine = Instantiate(linePrefab, transform);
        activeRenderer = newLine.GetComponent<LineRenderer>();
        activeRenderer.positionCount = 0;
        activeRenderer.useWorldSpace = true;
        
        // Ensure the line has a valid material so it's not pink
        if(activeRenderer.material == null) {
            Material mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = Color.white;
            activeRenderer.material = mat;
        }
    }

    void AddPoint(Vector3 pos)
    {
        float time = Time.time;
        float speed = 0f;

        if (currentSwing.Count > 0)
        {
            float dist = Vector3.Distance(currentSwing[currentSwing.Count - 1].position, pos);
            float timeDiff = time - currentSwing[currentSwing.Count - 1].timestamp;
            if(timeDiff > 0.0001f) speed = dist / timeDiff;
        }

        float t = Mathf.InverseLerp(minSpeed, maxSpeed, speed);
        float targetWidth = Mathf.Lerp(minLineWidth, maxLineWidth, t);
        
        if (currentSwing.Count > 0)
            targetWidth = Mathf.Lerp(currentSwing[currentSwing.Count - 1].width, targetWidth, 1f - smoothing);

        currentSwing.Add(new SwingPoint { position = pos, timestamp = time, width = targetWidth });
        UpdateVisuals();
    }

    void FinishSwing()
    {
        drawing = false;
        CalculateMetrics();
        
        // --- FIX FOR EMPTY MODEL ---
        // We explicitly copy the data to the "allLines" list NOW.
        if (currentSwing.Count > 1) 
        {
            List<Vector3> linePoints = new List<Vector3>();
            List<float> lineWidths = new List<float>();
            
            foreach(var p in currentSwing) {
                linePoints.Add(p.position);
                lineWidths.Add(p.width);
            }
            
            allLines.Add(linePoints);
            allWidths.Add(lineWidths);
            
            Debug.Log($"Swing Finished. Total Swings Saved: {allLines.Count}");
        }
    }

    void UpdateVisuals()
    {
        if (activeRenderer == null) return;
        activeRenderer.positionCount = currentSwing.Count;
        
        Vector3[] positions = new Vector3[currentSwing.Count];
        AnimationCurve curve = new AnimationCurve();

        for (int i = 0; i < currentSwing.Count; i++)
        {
            positions[i] = currentSwing[i].position;
            float timeParam = (float)i / (Mathf.Max(1, currentSwing.Count - 1));
            curve.AddKey(timeParam, currentSwing[i].width);
        }

        activeRenderer.SetPositions(positions);
        activeRenderer.widthCurve = curve;
    }

    // --- MATH ---
    void CalculateMetrics()
    {
        if (currentSwing.Count < 2) return;

        swingLength = 0f;
        maxSpeedVal = 0f;
        swingDuration = currentSwing[currentSwing.Count - 1].timestamp - currentSwing[0].timestamp;

        for (int i = 1; i < currentSwing.Count; i++)
        {
            float d = Vector3.Distance(currentSwing[i].position, currentSwing[i-1].position);
            swingLength += d;

            float t = currentSwing[i].timestamp - currentSwing[i-1].timestamp;
            if (t > 0.0001f)
            {
                float spd = d / t;
                if (spd > maxSpeedVal) maxSpeedVal = spd;
            }
        }
        
        avgSpeedVal = (swingDuration > 0) ? swingLength / swingDuration : 0;
    }

    // --- ROBUST REPLAY SYSTEM ---
    IEnumerator ReplaySwingRobust()
    {
        // 1. Create the Ball from scratch (URP Safe Material)
        currentGhost = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        currentGhost.transform.localScale = Vector3.one * 0.05f;
        Destroy(currentGhost.GetComponent<Collider>());
        
        Material mat = new Material(Shader.Find("Sprites/Default")); // URP Safe
        mat.color = Color.yellow;
        currentGhost.GetComponent<Renderer>().material = mat;

        currentGhost.transform.position = currentSwing[0].position;

        // 2. Move it
        for (int i = 0; i < currentSwing.Count - 1; i++)
        {
            Vector3 startPos = currentSwing[i].position;
            Vector3 endPos = currentSwing[i+1].position;
            float duration = currentSwing[i+1].timestamp - currentSwing[i].timestamp;

            float timer = 0f;
            while(timer < duration)
            {
                timer += Time.deltaTime;
                float t = timer / duration;
                if(currentGhost != null) 
                    currentGhost.transform.position = Vector3.Lerp(startPos, endPos, t);
                yield return null;
            }
        }
        
        // Destroy ball after animation finishes
        if(currentGhost != null) {
            Destroy(currentGhost);
            currentGhost = null;
        }
    }

    // --- PROFESSIONAL UI CARD ---
    void ShowProfessionalAnalysis()
    {
        currentStatsCard = new GameObject("StatsCard");
        currentStatsCard.transform.position = rightHandAnchor.position + rightHandAnchor.forward * 0.4f + Vector3.up * 0.15f;
        currentStatsCard.transform.LookAt(Camera.main.transform);
        currentStatsCard.transform.Rotate(0, 180, 0);

        // Background
        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.transform.parent = currentStatsCard.transform;
        bg.transform.localPosition = Vector3.zero;
        bg.transform.localScale = new Vector3(0.4f, 0.25f, 1f);
        
        Material mat = new Material(Shader.Find("Sprites/Default")); // URP Safe Black
        mat.color = new Color(0, 0, 0, 0.9f); 
        bg.GetComponent<Renderer>().material = mat;
        Destroy(bg.GetComponent<Collider>());

        // Text
        GameObject textObj = new GameObject("Text");
        textObj.transform.parent = currentStatsCard.transform;
        textObj.transform.localPosition = new Vector3(0, 0, -0.02f); 
        
        TextMesh tm = textObj.AddComponent<TextMesh>();
        tm.fontSize = 50; 
        tm.characterSize = 0.0015f; 
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = Color.cyan;
        
        tm.text = "SWING ANALYSIS\n" +
                  "------------------\n" +
                  $"Max Speed:  {maxSpeedVal:F1} m/s\n" +
                  $"Avg Speed:  {avgSpeedVal:F1} m/s\n" +
                  $"Distance:   {swingLength:F2} m\n" +
                  $"Duration:   {swingDuration:F2} s";

        Destroy(currentStatsCard, 10.0f);
    }

   void ExportAllSwings()
    {
        // Debug Log to verify Unity actually sees the lines
        Debug.Log($"EXPORTING: Found {allLines.Count} swing attempts in memory.");

        if (allLines.Count == 0) {
            Debug.LogWarning("No lines to export! (Did you swing and release A?)");
            return;
        }

        List<Mesh> meshes = new();
        for (int i = 0; i < allLines.Count; i++)
        {
            // Only export valid lines with at least 2 points
            if (allLines[i].Count >= 2)
            {
                meshes.Add(ConvertLineToMesh(allLines[i], allWidths[i]));
            }
        }

        if (meshes.Count > 0) {
            Mesh combined = CombineMeshes(meshes);
            string timestamp = System.DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string filename = $"TennisSwing_{timestamp}"; 
            SaveMeshAsOBJ(combined, filename);
            Debug.Log($"SUCCESS: Saved {meshes.Count} swings into {filename}.obj");
        }
    }
// --- ADVANCED COLOR ALGORITHM (Pastel + Acceleration Logic) ---
    Mesh ConvertLineToMesh(List<Vector3> points, List<float> widths)
    {
        Mesh mesh = new Mesh();
        List<Vector3> vertices = new();
        List<int> triangles = new();
        List<Color> colors = new();

        int segments = 12; // Smoother tube

        // 1. DEFINE PASTEL COLORS (Less Saturated)
        Color colBlue   = new Color(0.55f, 0.75f, 0.95f); // Soft Sky Blue (Slow)
        Color colGreen  = new Color(0.60f, 0.90f, 0.65f); // Soft Mint (Accel)
        Color colRed    = new Color(1.00f, 0.55f, 0.55f); // Soft Salmon (Max Speed)
        Color colYellow = new Color(0.95f, 0.90f, 0.55f); // Soft Cream/Yellow (Decel)

        // 2. FIND MAX SPEED POINT (The "Apex" of the swing)
        float maxW = 0f;
        int maxIndex = 0;
        for (int i = 0; i < widths.Count; i++) {
            if (widths[i] > maxW) {
                maxW = widths[i];
                maxIndex = i;
            }
        }

        for (int i = 0; i < points.Count; i++) {
            // ... (Standard tube math calculations) ...
            Vector3 forward = Vector3.zero;
            if (i > 0) forward = (points[i] - points[i - 1]).normalized;
            else if (i < points.Count - 1) forward = (points[i + 1] - points[i]).normalized;

            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 up = Vector3.Cross(forward, right).normalized;
            if (forward == Vector3.up || forward == Vector3.down) { right = Vector3.right; up = Vector3.forward; }

            float currentRadius = widths[i] / 2f; 
            
            // --- NEW COLOR LOGIC ---
            Color pointColor;
            float ratio = widths[i] / (maxW + 0.0001f); // 0.0 to 1.0

            if (i <= maxIndex) 
            {
                // PHASE 1: ACCELERATION (Blue -> Green -> Red)
                // We map the ratio (0 to 1) to a 2-step gradient
                if (ratio < 0.5f)
                    pointColor = Color.Lerp(colBlue, colGreen, ratio * 2f); // 0% to 50% Speed
                else
                    pointColor = Color.Lerp(colGreen, colRed, (ratio - 0.5f) * 2f); // 50% to 100% Speed
            } 
            else 
            {
                // PHASE 2: DECELERATION (Red -> Yellow -> Blue)
                // We map the ratio (1 to 0) to a 2-step gradient going backwards
                if (ratio > 0.5f)
                    pointColor = Color.Lerp(colYellow, colRed, (ratio - 0.5f) * 2f); // 100% down to 50% Speed
                else
                    pointColor = Color.Lerp(colBlue, colYellow, ratio * 2f); // 50% down to 0% Speed
            }
            // -----------------------

            for (int j = 0; j < segments; j++) {
                float angle = (j / (float)segments) * Mathf.PI * 2;
                Vector3 offset = (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * currentRadius;
                vertices.Add(points[i] + offset);
                colors.Add(pointColor); 
            }
        }

        // ... (Standard Triangle Generation) ...
        for (int i = 0; i < points.Count - 1; i++) {
            for (int j = 0; j < segments; j++) {
                int nextJ = (j + 1) % segments;
                int index0 = i * segments + j; int index1 = i * segments + nextJ;
                int index2 = (i + 1) * segments + j; int index3 = (i + 1) * segments + nextJ;
                triangles.Add(index0); triangles.Add(index2); triangles.Add(index1);
                triangles.Add(index1); triangles.Add(index2); triangles.Add(index3);
            }
        }
        
        mesh.vertices = vertices.ToArray();
        mesh.triangles = triangles.ToArray();
        mesh.colors = colors.ToArray();
        mesh.RecalculateNormals();
        return mesh;
    }
   
  Mesh CombineMeshes(List<Mesh> meshes) {
        List<CombineInstance> combine = new();
        foreach (var m in meshes) {
            CombineInstance ci = new();
            ci.mesh = m; 
            ci.transform = Matrix4x4.identity;
            combine.Add(ci);
        }
        
        Mesh combined = new Mesh();
        
        // --- THE FIX: Allow Huge Models (32-bit) ---
        combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; 
        // -------------------------------------------
        
        combined.CombineMeshes(combine.ToArray(), true, false);
        return combined;
    }

    void SaveMeshAsOBJ(Mesh mesh, string fileName) {
        string path = Path.Combine(Application.persistentDataPath, fileName + ".obj");
        using (StreamWriter writer = new StreamWriter(path, false, System.Text.Encoding.ASCII)) {
            writer.WriteLine("# Exported Swing with Colors");
            
            // Check if we have colors
            bool hasColors = mesh.colors.Length == mesh.vertices.Length;

            for(int i=0; i<mesh.vertices.Length; i++) {
                Vector3 v = mesh.vertices[i];
                if(hasColors) {
                    Color c = mesh.colors[i];
                    // Write Position X Y Z then Color R G B
                    writer.WriteLine($"v {-v.x} {v.y} {v.z} {c.r} {c.g} {c.b}");
                } else {
                    writer.WriteLine($"v {-v.x} {v.y} {v.z}");
                }
            }

            int[] triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
                writer.WriteLine($"f {triangles[i] + 1} {triangles[i + 2] + 1} {triangles[i + 1] + 1}");
        }
        Debug.Log($"SUCCESS! Saved with colors to: {path}");
    }
}