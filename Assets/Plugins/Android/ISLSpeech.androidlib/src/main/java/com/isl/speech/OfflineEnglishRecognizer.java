package com.isl.speech;

import android.content.Context;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import org.json.JSONObject;
import org.vosk.Model;
import org.vosk.Recognizer;
import java.io.*;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;

/** Embedded microphone recognition: no Google/Meta speech service, network or API key. */
public final class OfflineEnglishRecognizer {
    public interface Listener {
        void onReady();
        void onPartial(String text);
        void onFinal(String text);
        void onError(String message);
        void onStopped();
    }
    private final Context context;
    private final Listener listener;
    private volatile boolean running, cancelled, disposed;
    private Model model;
    private Thread thread;

    public OfflineEnglishRecognizer(Context context, Listener listener) {
        this.context = context.getApplicationContext(); this.listener = listener;
    }
    public synchronized void start() {
        if (disposed || (thread != null && thread.isAlive())) return;
        running = true; cancelled = false;
        thread = new Thread(this::capture, "ISL offline speech"); thread.start();
    }
    public void stop() { running = false; }
    public void cancel() { cancelled = true; running = false; }
    public synchronized void dispose() {
        disposed = true; cancel();
        if ((thread == null || !thread.isAlive()) && model != null) { model.close(); model = null; }
    }
    private void capture() {
        AudioRecord audio = null;
        Recognizer recognizer = null;
        try {
            if (model == null) model = new Model(unpackModel().getAbsolutePath());
            if (cancelled || disposed) return;
            recognizer = new Recognizer(model, 16000f);
            int buffer = Math.max(8192, AudioRecord.getMinBufferSize(16000,
                    AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT) * 2);
            audio = new AudioRecord(MediaRecorder.AudioSource.VOICE_RECOGNITION, 16000,
                    AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, buffer);
            if (audio.getState() != AudioRecord.STATE_INITIALIZED) throw new IOException("Microphone initialization failed");
            audio.startRecording(); listener.onReady();
            byte[] bytes = new byte[4096]; String previous = ""; boolean delivered = false;
            while (running && !disposed) {
                int count = audio.read(bytes, 0, bytes.length);
                if (count < 0) throw new IOException("Microphone read failed: " + count);
                if (count == 0) continue;
                boolean endpoint = recognizer.acceptWaveForm(bytes, count);
                String text = new JSONObject(endpoint ? recognizer.getResult() : recognizer.getPartialResult())
                        .optString(endpoint ? "text" : "partial", "").trim();
                if (cancelled || disposed) break;
                if (endpoint && !text.isEmpty()) { listener.onFinal(text); delivered = true; break; }
                if (!endpoint && !text.isEmpty() && !text.equals(previous)) { previous = text; listener.onPartial(text); }
            }
            if (!cancelled && !disposed && !delivered) {
                String text = new JSONObject(recognizer.getFinalResult()).optString("text", "").trim();
                if (!text.isEmpty()) listener.onFinal(text);
            }
        } catch (Exception | LinkageError error) {
            if (!cancelled && !disposed) listener.onError(error.toString());
        } finally {
            if (audio != null) { try { audio.stop(); } catch (IllegalStateException ignored) { } audio.release(); }
            if (recognizer != null) recognizer.close();
            running = false;
            synchronized (this) {
                if (disposed && model != null) { model.close(); model = null; }
                thread = null;
            }
            listener.onStopped();
        }
    }
    private File unpackModel() throws IOException {
        File base = new File(context.getFilesDir(), "isl-speech-v1");
        File directory = new File(base, "vosk-model-small-en-in-0.4");
        File marker = new File(directory, ".complete");
        if (marker.isFile()) return directory;
        if (!base.isDirectory() && !base.mkdirs()) throw new IOException("Cannot create speech model directory");
        String prefix = base.getCanonicalPath() + File.separator;
        try (ZipInputStream zip = new ZipInputStream(new BufferedInputStream(
                context.getAssets().open("ISLSpeech/vosk-model-small-en-in-0.4.zip")))) {
            ZipEntry entry; byte[] buffer = new byte[65536];
            while ((entry = zip.getNextEntry()) != null) {
                if (disposed || cancelled) throw new IOException("Speech setup cancelled");
                File output = new File(base, entry.getName());
                if (!output.getCanonicalPath().startsWith(prefix)) throw new IOException("Unsafe model archive entry");
                if (entry.isDirectory()) { if (!output.isDirectory() && !output.mkdirs()) throw new IOException("Cannot create model folder"); continue; }
                File parent = output.getParentFile();
                if (!parent.isDirectory() && !parent.mkdirs()) throw new IOException("Cannot create model folder");
                try (OutputStream stream = new BufferedOutputStream(new FileOutputStream(output))) {
                    int count; while ((count = zip.read(buffer)) != -1) stream.write(buffer, 0, count);
                }
            }
        }
        if (!new File(directory, "am/final.mdl").isFile()) throw new IOException("Speech model is incomplete");
        if (!marker.createNewFile() && !marker.isFile()) throw new IOException("Cannot mark model complete");
        return directory;
    }
}
