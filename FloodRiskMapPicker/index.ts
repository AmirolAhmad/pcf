/// <reference types="powerapps-component-framework" />
/// <reference types="google.maps" />
import { IInputs, IOutputs } from "./generated/ManifestTypes";
import * as React from "react";

// Module-level promise prevents duplicate <script> injection across mounts
let mapsScriptPromise: Promise<void> | null = null;

function loadMapsScript(apiKey: string): Promise<void> {
  const win = window as typeof window & { google?: { maps?: unknown } };
  if (win.google?.maps) return Promise.resolve();
  if (mapsScriptPromise) return mapsScriptPromise;
  mapsScriptPromise = new Promise<void>((resolve, reject) => {
    const script = document.createElement("script");
    // marker library required for AdvancedMarkerElement
    script.src = `https://maps.googleapis.com/maps/api/js?key=${apiKey}&libraries=places,marker`;
    script.async = true;
    script.defer = true;
    script.onload = () => resolve();
    script.onerror = () => {
      mapsScriptPromise = null; // allow retry on next mount
      reject(new Error("Google Maps failed to load"));
    };
    document.head.appendChild(script);
  });
  return mapsScriptPromise;
}

interface MapProps {
  googleApiKey: string;
  proxyApiUrl: string;
  externalLat: number;
  externalLng: number;
  onLocationChange: (lat: number, lng: number, address: string) => void;
  onFloodRiskResult: (
    score: number | null,
    riskLevel: string,
    adrStdDev: number | null,
    status: string
  ) => void;
}

const FloodRiskMapComponent: React.FC<MapProps> = (props) => {
  const mapDivRef = React.useRef<HTMLDivElement>(null);
  // Container div where the PlaceAutocompleteElement web component is injected
  const autocompleteContainerRef = React.useRef<HTMLDivElement>(null);
  const mapRef = React.useRef<google.maps.Map | null>(null);
  const markerRef = React.useRef<google.maps.marker.AdvancedMarkerElement | null>(null);

  // Refs for values used in async handlers — avoids stale closures
  const latRef = React.useRef(props.externalLat);
  const lngRef = React.useRef(props.externalLng);
  const addressRef = React.useRef("");
  const proxyApiUrlRef = React.useRef(props.proxyApiUrl);
  const onLocationChangeRef = React.useRef(props.onLocationChange);
  const onFloodRiskResultRef = React.useRef(props.onFloodRiskResult);
  const isSubmittingRef = React.useRef(false);

  // Keep refs current on every render without re-running effects
  proxyApiUrlRef.current = props.proxyApiUrl;
  onLocationChangeRef.current = props.onLocationChange;
  onFloodRiskResultRef.current = props.onFloodRiskResult;

  const [mapsLoaded, setMapsLoaded] = React.useState(
    () => !!(window as typeof window & { google?: { maps?: unknown } }).google?.maps
  );
  const [loadError, setLoadError] = React.useState("");
  const [isSubmitting, setIsSubmitting] = React.useState(false);
  const [statusMsg, setStatusMsg] = React.useState("");

  // Load Maps script once; null-reset on error allows retry on remount
  React.useEffect(() => {
    if (mapsLoaded || !props.googleApiKey) return;
    loadMapsScript(props.googleApiKey)
      .then(() => setMapsLoaded(true))
      .catch(() => setLoadError("Failed to load Google Maps. Check your API key."));
  }, [props.googleApiKey]);

  // Initialize map and register listeners — runs once when Maps becomes available
  React.useEffect(() => {
    if (!mapsLoaded || !mapDivRef.current || !autocompleteContainerRef.current) return;

    // Store local refs for cleanup — ref.current may be null by then
    const mapDiv = mapDivRef.current;
    const autocompleteContainer = autocompleteContainerRef.current;

    const map = new google.maps.Map(mapDiv, {
      center: { lat: latRef.current, lng: lngRef.current },
      zoom: 15,
      mapId: "DEMO_MAP_ID", // required for AdvancedMarkerElement
    });

    // AdvancedMarkerElement replaces the deprecated google.maps.Marker
    const marker = new google.maps.marker.AdvancedMarkerElement({
      position: { lat: latRef.current, lng: lngRef.current },
      map,
      gmpDraggable: true,
    });

    // PlaceAutocompleteElement replaces the deprecated google.maps.places.Autocomplete
    const autocomplete = new google.maps.places.PlaceAutocompleteElement();
    autocomplete.style.width = "100%";
    autocomplete.style.marginBottom = "8px";
    autocomplete.style.display = "block";
    autocompleteContainer.appendChild(autocomplete);

    mapRef.current = map;
    markerRef.current = marker;

    // gmp-select fires when the user picks a prediction (GA API — not gmp-placeselect)
    const handlePlaceSelect = async (e: Event) => {
      const { placePrediction } = e as google.maps.places.PlacePredictionSelectEvent;
      if (!placePrediction) return;
      const place = placePrediction.toPlace();
      await place.fetchFields({ fields: ["displayName", "formattedAddress", "location"] });
      if (!place.location) return;
      const lat = place.location.lat();
      const lng = place.location.lng();
      const address = place.formattedAddress ?? place.displayName ?? "";
      latRef.current = lat;
      lngRef.current = lng;
      addressRef.current = address;
      map.setCenter(place.location);
      marker.position = place.location;
      onLocationChangeRef.current(lat, lng, address);
    };
    autocomplete.addEventListener("gmp-select", handlePlaceSelect);

    // gmp-dragend fires when the user finishes dragging the marker
    const handleDragEnd = async (e: Event) => {
      const mapEvent = e as unknown as google.maps.MapMouseEvent;
      const pos = mapEvent.latLng;
      if (!pos) return;
      const lat = pos.lat();
      const lng = pos.lng();
      latRef.current = lat;
      lngRef.current = lng;
      let address = `${lat}, ${lng}`;
      try {
        const res = await fetch(
          `${proxyApiUrlRef.current}/api/maps/reverse-geocode?lat=${lat}&lng=${lng}`
        );
        if (res.ok) {
          const data = await res.json();
          address = data.results?.[0]?.formatted_address ?? address;
        }
      } catch { /* fall back to coordinate string */ }
      addressRef.current = address;
      onLocationChangeRef.current(lat, lng, address);
    };
    marker.addEventListener("gmp-dragend", handleDragEnd);

    return () => {
      autocomplete.removeEventListener("gmp-select", handlePlaceSelect);
      marker.removeEventListener("gmp-dragend", handleDragEnd);
      marker.map = null;
      if (autocompleteContainer.contains(autocomplete)) {
        autocompleteContainer.removeChild(autocomplete);
      }
      mapRef.current = null;
      markerRef.current = null;
    };
  }, [mapsLoaded]);

  // Sync map when Power Apps pushes new coordinates (e.g. loading a saved record)
  React.useEffect(() => {
    if (!mapRef.current || !markerRef.current) return;
    if (props.externalLat === latRef.current && props.externalLng === lngRef.current) return;
    latRef.current = props.externalLat;
    lngRef.current = props.externalLng;
    const pos = { lat: props.externalLat, lng: props.externalLng };
    mapRef.current.setCenter(pos);
    markerRef.current.position = pos; // AdvancedMarkerElement uses .position, not .setPosition()
  }, [props.externalLat, props.externalLng]);

  const handleSubmit = async () => {
    if (isSubmittingRef.current) return;
    isSubmittingRef.current = true;
    setIsSubmitting(true);
    setStatusMsg("Processing Moody's flood risk...");
    onFloodRiskResultRef.current(null, "", null, "RUNNING");

    try {
      const res = await fetch(`${proxyApiUrlRef.current}/api/moodys/flood-risk`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name: "Selected Location",
          activity: "office",
          street1: addressRef.current || "selected address",
          city: "", state: "", postalCode: "", country: "",
          latitude: latRef.current,
          longitude: lngRef.current,
        }),
      });

      if (!res.ok) {
        const text = await res.text();
        throw new Error(text || `HTTP ${res.status}`);
      }

      const data = await res.json();
      // Guard against null/undefined before Number() to avoid NaN in bound FP fields
      const score = data.floodsScore != null ? Number(data.floodsScore) : null;
      const adrStdDev = data.floodsAdrStdDev != null ? Number(data.floodsAdrStdDev) : null;
      const riskLevel: string = data.floodsRiskLevel ?? "";
      const moodysStatus: string = data.status ?? "FINISHED";

      setStatusMsg(
        `Flood Score: ${score ?? "N/A"} | Risk: ${riskLevel} | ADR Std Dev: ${adrStdDev ?? "N/A"}`
      );
      onFloodRiskResultRef.current(score, riskLevel, adrStdDev, moodysStatus);
    } catch (err) {
      const message = err instanceof Error ? err.message : String(err);
      setStatusMsg(`Failed to get Moody's flood risk: ${message}`);
      onFloodRiskResultRef.current(null, "", null, "ERROR");
    } finally {
      isSubmittingRef.current = false;
      setIsSubmitting(false);
    }
  };

  if (loadError) {
    return React.createElement("div", { style: { color: "red", padding: "8px" } }, loadError);
  }

  return React.createElement(
    "div",
    { style: { fontFamily: "sans-serif", width: "100%" } },
    // position/zIndex ensure the widget's suggestion dropdown renders above the map div below it
    React.createElement("div", {
      ref: autocompleteContainerRef,
      style: { position: "relative", zIndex: 10 },
    }),
    React.createElement("div", {
      ref: mapDivRef,
      style: { width: "100%", height: "420px", marginBottom: "8px" },
    }),
    React.createElement(
      "button",
      {
        onClick: handleSubmit,
        disabled: isSubmitting,
        style: { padding: "8px 12px", cursor: isSubmitting ? "not-allowed" : "pointer" },
      },
      isSubmitting ? "Processing..." : "Submit Flood Risk"
    ),
    statusMsg
      ? React.createElement("div", { style: { marginTop: "8px", fontSize: "13px" } }, statusMsg)
      : null
  );
};

export class FloodRiskMapPickerV2 implements ComponentFramework.ReactControl<IInputs, IOutputs> {
  private notifyOutputChanged!: () => void;
  private lat = 3.155554;
  private lng = 101.697993;
  private formattedAddress = "";
  private floodsScore: number | null = null;
  private floodsRiskLevel = "";
  private floodsAdrStdDev: number | null = null;
  private moodysStatus = "";

  public init(
    context: ComponentFramework.Context<IInputs>,
    notifyOutputChanged: () => void
  ): void {
    this.notifyOutputChanged = notifyOutputChanged;
    // Use != null so that 0 (valid equatorial coordinate) is not discarded
    const latRaw = context.parameters.Latitude.raw;
    const lngRaw = context.parameters.Longitude.raw;
    if (latRaw != null) this.lat = latRaw;
    if (lngRaw != null) this.lng = lngRaw;
  }

  public updateView(context: ComponentFramework.Context<IInputs>): React.ReactElement {
    const latRaw = context.parameters.Latitude.raw;
    const lngRaw = context.parameters.Longitude.raw;

    return React.createElement(FloodRiskMapComponent, {
      googleApiKey: context.parameters.GoogleApiKey.raw ?? "",
      proxyApiUrl: context.parameters.ProxyApiUrl.raw ?? "",
      externalLat: latRaw != null ? latRaw : this.lat,
      externalLng: lngRaw != null ? lngRaw : this.lng,
      onLocationChange: (lat, lng, address) => {
        this.lat = lat;
        this.lng = lng;
        this.formattedAddress = address;
        this.notifyOutputChanged();
      },
      onFloodRiskResult: (score, riskLevel, adrStdDev, status) => {
        this.floodsScore = score;
        this.floodsRiskLevel = riskLevel;
        this.floodsAdrStdDev = adrStdDev;
        this.moodysStatus = status;
        this.notifyOutputChanged();
      },
    });
  }

  public getOutputs(): IOutputs {
    return {
      Latitude: this.lat,
      Longitude: this.lng,
      FormattedAddress: this.formattedAddress,
      FloodsScore: this.floodsScore ?? undefined,
      FloodsRiskLevel: this.floodsRiskLevel,
      FloodsAdrStdDev: this.floodsAdrStdDev ?? undefined,
      MoodysStatus: this.moodysStatus,
    };
  }

  public destroy(): void {
    // React handles all listener cleanup via useEffect return functions
  }
}
