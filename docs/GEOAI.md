# GeoAI and deep learning (`geoai` toolset)

[← Back to the README](../README.md)

**Always start with `pro_geoai_info` (what="environment").** Deep-learning failures in
ArcGIS arrive late and opaque; this reports the Image Analyst licence, whether
`arcpy.geoai` is present, the torch version and whether a CUDA GPU exists.

## Three ways to work, from least to most effort

**1. Describe what you want, in words** — no model, no training, no class list:

```
pro_geoai_text(
    in_raster = "imagery/scene.tif",
    prompt = "swimming pool",           # or "solar panel", "flooded road"
    box_threshold = 0.25,
    text_threshold = 0.25)
```

Returns each detection's label and confidence. A grounded vision-language model
(GroundingDINO + BERT) does the work. Raise the thresholds if you get false
positives, lower them if you get nothing.

> **Caveats, measured on this CPU-only machine:** 731 s for one 1024×1024 image and
> 156 s for one 512×512 tile. In **both** runs the returned boxes were zero-size at the
> raster's top-left corner, and a scene with dozens of buildings produced a single
> detection — so do not rely on it to *locate* things yet. The cause was not found (a GPU
> and other tile sizes were not tried). On CPU, run it through `pro_batch(..., background=true)`.

**2. "More like this"** — label ONE example, find the rest, still no training:

```
pro_geoai_infer(task="embeddings", in_data=..., out_embeddings=..., model_definition=...)
pro_geoai_infer(task="similar", embedding_features=..., query_features=...,
                out_features=..., threshold=0.8)
```

A vision foundation model (DINOv3-class, SAM) turns the imagery into embedding
vectors; similarity search then replaces training entirely.

**3. Train your own** — when you need a specific, repeatable classifier:

```
pro_geoai_train(action="export", in_raster=..., out_folder=..., in_class_data=...,
                task="object_detection")
pro_geoai_train(action="train", in_folder=..., out_folder=..., model_type="FASTERRCNN", max_epochs=20)
pro_geoai_infer(task="detect", in_raster=..., out_features=..., model_definition=...)
```

`pro_geoai_train(action="train_and_detect")` chains all three. `pro_geoai_info(what="model_types")` lists the
valid model types per task, and the training format is derived from `task` so it
cannot mismatch what you later train — the classic "trained for two hours, then
it failed" bug.

## Getting imagery

Any georeferenced raster works. For a quick test you can pull real satellite
imagery from Esri's World Imagery service:

```
https://services.arcgisonline.com/arcgis/rest/services/World_Imagery/
    MapServer/export?bbox=<xmin,ymin,xmax,ymax>&bboxSR=3857&imageSR=3857
    &size=1024,1024&format=tiff&f=image
```

Write a matching `.tfw` world file so the result is georeferenced.

## Deep-learning notebooks — interview first, then a script (`geoai` toolset)

One tool: **`pro_dl_notebook`**. You say what you want; it does **not** guess batch size or
epochs. It replies with a recommended model and the questions to ask, you answer, and it
writes an `.ipynb` whose cells follow the same steps as a hand-written `arcgis.learn`
notebook — one step per cell, so you run it one cell at a time inside ArcGIS Pro.

1. `pro_dl_notebook(goal="a model that classifies objects")` → `status=ask_user`: the
   recommended model plus the questions (batch size, epochs, learning rate, chip size,
   backbone, mixed precision, early stopping…). Plain *"classification"* is ambiguous, so
   it returns `status=choose` (pixel / object / detect) instead of guessing.
2. The agent asks you in chat.
3. Same call again with your answers → `status=created`, saved in the **open Pro
   project's folder** (found through the live bridge). It refuses until `training_data`,
   `batch_size` and `epochs` are given (`data_path_later=true` waives only the path, and
   only when you said you will type it yourself).

| What you say | Model | Export format |
| --- | --- | --- |
| detect / segment buildings, each its own shape | Mask R-CNN | `RCNN_Masks` |
| boxes or counts | Faster R-CNN, RetinaNet, SSD, YOLOv3, DETReg, RT-DETR v2 | `PASCAL_VOC_rectangles` / `KITTI_rectangles` |
| classify **every pixel** (land cover) | U-Net, DeepLab, PSPNet, SAM + LoRA | `Classified_Tiles` |
| classify **each object** (roof type, damaged/intact) | Feature Classifier | `Labeled_Tiles` / `MultiLabeled_Tiles` / `Imagenet` |
| just "classification" | asks which of the three | — |
| **change detection** | asks: Esri's ready-made model, or train your own | — |
| change detection, ready-made ("from Esri") | **Esri Building Change Detection** — no training | two aligned 10-20 cm images |
| change detection, your own labels | Change Detector | `Classified_Tiles` exported with `in_raster2` |

**Esri's ready-made Building Change Detection** is a different kind of notebook: nothing is
trained, so it asks only for the *before* and *after* images (no batch size or epochs), then
downloads the model from ArcGIS Online, runs `DetectChangeUsingDeepLearning`, saves the
result and adds it to the map. Read its limits first (taken from the item page): it needs
**10-20 cm** aerial/drone imagery for both dates, accurately aligned; it outputs a
continuous change-magnitude raster, not a binary map; it works best in less densely
populated urban areas; Esri says it **cannot be fine-tuned**; and the item is flagged
**Requires Subscription** under the Esri Master License Agreement. The notebook prints the
licence before it downloads anything. (It is the only ready-made model wired up so far;
Esri publishes 170 deep-learning packages.)

Cell order of the training notebooks (mirrors the course notebook): environment check → imports → parameters →
`prepare_data` → `data.classes` → `show_batch` → model → `supported_datasets` →
`lr_find` → `fit` → `plot_losses` → metrics → `show_results` → `save` → optional
inference (`DetectObjectsUsingDeepLearning`, `ClassifyPixelsUsingDeepLearning` or
`ClassifyObjectsUsingDeepLearning`, matching the model). The metric cell depends on what
the class really has: detectors `average_precision_score`, pixel models `accuracy` /
`per_class_metrics` / `mIOU`, Feature Classifier `plot_confusion_matrix`, SAM + LoRA none.

Every constructor and `fit` argument the generator emits was read from the installed
`arcgis.learn` with `inspect.signature`; model-specific ones go in `options`
(e.g. `{"pointrend": true}`) and anything the class does not accept is refused.

**Adding the notebook to your project.** A `.ipynb` dropped into the project folder is
**not** picked up: Pro records notebooks as `projectItems` inside the `.aprx`, and neither `arcpy`
nor the public SDK can add one from outside (an attempt through the add-in was tried and removed).
Add it by hand: Catalog pane, right-click **Notebooks → Add and Open Notebook**, choose the file.

> What was verified: the generated cells compile, the files pass `nbformat.validate`,
> and the environment-check, import and parameter cells were executed on Pro's
> interpreter (the `prepare_data` cell then stops at a missing data path, as it should).
> What was **not**: the training and inference cells have never run on real labelled
> data here — there is no labelled-buildings dataset and no CUDA GPU on this machine.
