using System;
using Meta.XR;
using Unity.InferenceEngine;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace ISL.Quest
{
    /// <summary>Person class (COCO 0) from Meta's YOLOv9 sample; depth supplies world scale.</summary>
    public sealed class QuestPersonDetector : MonoBehaviour
    {
        public QuestShowcase Showcase;
        public PassthroughCameraAccess CameraAccess;
        public EnvironmentRaycastManager Depth;
        public ModelAsset Model;
        [Range(.3f,.9f)] public float Confidence = .55f;
        [Range(.2f,2f)] public float Interval = .5f;
        Worker worker;
        Tensor<float> input;
        RenderTexture snapshot;
        int width,height;
        bool busy, destroyed, permissionPending;
        float nextRun;
        DateTime lastFrame;
        const string CameraPermission = "horizonos.permission.HEADSET_CAMERA";

        void Start()
        {
            CameraAccess.enabled = false;
            Depth.enabled=false;
            if (Model == null) { Showcase.SetStatus("Detection model missing. Controller placement is available."); enabled=false; return; }
            var model = ModelLoader.Load(Model);
            height=model.inputs[0].shape.Get(2); width=model.inputs[0].shape.Get(3);
            worker=new Worker(model, BackendType.GPUCompute);
            input=new Tensor<float>(new TensorShape(1,3,height,width));
            snapshot=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32);
            snapshot.Create();
        }

        void Update()
        {
            if (destroyed || worker==null) return;
            if (!Showcase.FollowDetectedPerson)
            { if(CameraAccess.enabled) CameraAccess.enabled=false; if(Depth.enabled) Depth.enabled=false; return; }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(CameraPermission))
            {
                if(permissionPending) return;
                permissionPending=true;
                var callbacks=new PermissionCallbacks();
                callbacks.PermissionGranted += _ => { permissionPending=false; if(!destroyed) CameraAccess.enabled=true; };
                callbacks.PermissionDenied += _ => { permissionPending=false; if(destroyed) return; Showcase.FollowDetectedPerson=false; Showcase.SetStatus("Headset camera permission denied. Controller placement is available."); };
                Permission.RequestUserPermission(CameraPermission,callbacks);
                return;
            }
#endif
            // Floor-level XR tracking supplies the calibrated plane. Do not require
            // scene permission or a background depth hit to position a visible person.
            if(!CameraAccess.enabled) CameraAccess.enabled=true;
            if (!CameraAccess.IsPlaying || busy || Time.unscaledTime<nextRun || lastFrame==CameraAccess.Timestamp) return;
            lastFrame=CameraAccess.Timestamp;
            RunDetection();
        }

        async void RunDetection()
        {
            busy=true; nextRun=Time.unscaledTime+Interval;
            Tensor<float> boxes=null,scores=null; Tensor<int> classes=null;
            try
            {
                var pose=CameraAccess.GetCameraPose();
                Graphics.Blit(CameraAccess.GetTexture(),snapshot);
                TextureConverter.ToTensor(snapshot,input,new TextureTransform().SetDimensions(width,height,3));
                worker.Schedule(input);
                boxes=await ((Tensor<float>)worker.PeekOutput(0)).ReadbackAndCloneAsync();
                classes=await ((Tensor<int>)worker.PeekOutput(1)).ReadbackAndCloneAsync();
                scores=await ((Tensor<float>)worker.PeekOutput(2)).ReadbackAndCloneAsync();
                if(destroyed || !Showcase.FollowDetectedPerson || !CameraAccess.IsPlaying || Time.unscaledTime-nextRun>1f) return;
                int best=-1; float rank=float.NegativeInfinity;
                for(int i=0;i<scores.shape[0];i++)
                {
                    if(classes[i]!=0 || scores[i]<Confidence) continue;
                    float x=(boxes[i,0]+boxes[i,2])/(2*width);
                    float top=boxes[i,1]/height,bottom=boxes[i,3]/height;
                    if(top<.02f || bottom>.98f || bottom-top<.15f) continue;
                    float priority=scores[i]-.3f*Mathf.Abs(x-.5f);
                    if(priority>rank) { best=i; rank=priority; }
                }
                if(best<0) return;
                float xCenter=(boxes[best,0]+boxes[best,2])/(2*width);
                var topRay=CameraAccess.ViewportPointToRay(new Vector2(xCenter,1-boxes[best,1]/height),pose);
                var bottomRay=CameraAccess.ViewportPointToRay(new Vector2(xCenter,1-boxes[best,3]/height),pose);
                float floor=Showcase.Head.parent!=null ? Showcase.Head.parent.position.y : 0;
                // Ground intersection measures planar viewer-to-person distance. Depth at the
                // torso may belong to a wall behind a moving person, so never use it for range.
                if(QuestPlacementGeometry.TryGroundedPerson(topRay,bottomRay,Showcase.Head.position,floor,
                    out var feet,out float personHeight)) Showcase.AcceptDetection(feet,personHeight);
            }
            catch(Exception error)
            {
                if(!destroyed)
                { Showcase.FollowDetectedPerson=false; Showcase.SetStatus("Person detection stopped: "+error.Message+". Use controller placement."); Debug.LogException(error); }
            }
            finally
            {
                boxes?.Dispose(); classes?.Dispose(); scores?.Dispose(); busy=false;
                if(destroyed) Release();
            }
        }
        void OnApplicationPause(bool paused)
        { if(paused && CameraAccess!=null) CameraAccess.enabled=false; }
        void OnDestroy() { destroyed=true; if(!busy) Release(); }
        void Release()
        {
            worker?.Dispose(); worker=null; input?.Dispose(); input=null;
            if(snapshot!=null) { snapshot.Release(); Destroy(snapshot); snapshot=null; }
        }
    }
}
