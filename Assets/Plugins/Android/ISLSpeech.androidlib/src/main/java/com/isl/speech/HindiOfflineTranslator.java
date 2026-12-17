package com.isl.speech;

import android.app.Activity;
import java.util.HashMap;
import java.util.Map;

import com.google.android.gms.tasks.OnFailureListener;
import com.google.android.gms.tasks.OnSuccessListener;
import com.google.mlkit.common.model.DownloadConditions;
import com.google.mlkit.nl.translate.TranslateLanguage;
import com.google.mlkit.nl.translate.Translation;
import com.google.mlkit.nl.translate.Translator;
import com.google.mlkit.nl.translate.TranslatorOptions;

/** Hindi/Kannada -> English using separate on-device ML Kit models. */
public final class HindiOfflineTranslator {
    public interface Callback {
        void onSuccess(String translatedText);
        void onError(String message);
    }

    private static final Map<String, Translator> translators = new HashMap<>();

    private HindiOfflineTranslator() { }

    public static void translate(Activity activity, String text, String sourceLanguage, Callback callback) {
        if (activity == null || callback == null) return;
        try {
            if (!"hi".equals(sourceLanguage) && !"kn".equals(sourceLanguage)) {
                callback.onError("Unsupported translation language: " + sourceLanguage);
                return;
            }
            Translator active = getTranslator(sourceLanguage);
            DownloadConditions conditions = new DownloadConditions.Builder().requireWifi().build();
            active.downloadModelIfNeeded(conditions)
                .addOnSuccessListener(activity, unused -> active.translate(text)
                    .addOnSuccessListener(activity, translated -> callback.onSuccess(translated))
                    .addOnFailureListener(activity, error -> callback.onError(message(error))))
                .addOnFailureListener(activity, error -> callback.onError(
                    ("kn".equals(sourceLanguage) ? "Kannada" : "Hindi") +
                    " offline translation model unavailable. Connect to Wi-Fi, then try again. " + message(error)));
        } catch (Exception error) {
            callback.onError(message(error));
        }
    }

    private static synchronized Translator getTranslator(String language) {
        Translator translator = translators.get(language);
        if (translator == null) {
            TranslatorOptions options = new TranslatorOptions.Builder()
                .setSourceLanguage("kn".equals(language) ? TranslateLanguage.KANNADA : TranslateLanguage.HINDI)
                .setTargetLanguage(TranslateLanguage.ENGLISH)
                .build();
            translator = Translation.getClient(options);
            translators.put(language, translator);
        }
        return translator;
    }

    private static String message(Exception error) {
        String detail = error == null ? null : error.getLocalizedMessage();
        return detail == null || detail.length() == 0 ? "Translation failed." : detail;
    }
}
