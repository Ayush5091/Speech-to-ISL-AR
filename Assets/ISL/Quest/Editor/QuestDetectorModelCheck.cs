using System;
using System.IO;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEngine;

namespace ISL.Quest.Editor
{
    public static class QuestDetectorModelCheck
    {
        static bool busy;
        [InitializeOnLoadMethod]
        static void Watch() => EditorApplication.update += Poll;
        static void Poll()
        {
            if(busy || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer || EditorApplication.isPlaying) return;
            if(!File.Exists("Logs/Quest/model.request") || File.Exists("Logs/Quest/scene.request")) return;
            File.Delete("Logs/Quest/model.request"); Run();
        }
        [MenuItem("Tools/ISL/Quest/Validate Detector Model")]
        public static void Run()
        {
            if(busy) return;
            busy=true;
            Texture2D texture=null;
            Worker worker=null;
            Tensor<float> input=null,boxes=null,scores=null;
            Tensor<int> classes=null;
            try
            {
                texture=new Texture2D(2,2,TextureFormat.RGB24,false);
                if(!texture.LoadImage(File.ReadAllBytes("Tools/QuestValidation/person-reference.jpg"))) throw new Exception("Reference image cannot be decoded");
                var model=ModelLoader.Load(AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/ISL/Quest/Models/person-yolov9.sentis"));
                int height=model.inputs[0].shape.Get(2),width=model.inputs[0].shape.Get(3);
                worker=new Worker(model,BackendType.GPUCompute);
                input=new Tensor<float>(new TensorShape(1,3,height,width));
                TextureConverter.ToTensor(texture,input,new TextureTransform().SetDimensions(width,height,3));
                worker.Schedule(input);
                // This is an explicit Editor diagnostic. Synchronous readback also
                // works when the Game view isn't rendering a player frame.
                boxes=((Tensor<float>)worker.PeekOutput(0)).ReadbackAndClone();
                classes=((Tensor<int>)worker.PeekOutput(1)).ReadbackAndClone();
                scores=((Tensor<float>)worker.PeekOutput(2)).ReadbackAndClone();
                float best=0;
                for(int i=0;i<scores.shape[0];i++) if(classes[i]==0) best=Mathf.Max(best,scores[i]);
                if(best<.55f) throw new Exception("No confident person detection; highest person score="+best);
                File.WriteAllText("Logs/Quest/model-validation.txt","PASS: actual GPU inference detected a person in the dictionary reference image; score="+best.ToString("F3")+"; input="+width+"x"+height+"; candidate boxes="+boxes.shape[0]+". This is an Editor model check, not a headset camera/depth check.");
            }
            catch(Exception error) { File.WriteAllText("Logs/Quest/model-validation.txt","FAIL: "+error); Debug.LogException(error); }
            finally { boxes?.Dispose();classes?.Dispose();scores?.Dispose();input?.Dispose();worker?.Dispose();if(texture!=null) UnityEngine.Object.DestroyImmediate(texture);busy=false; }
        }
    }
}
