import { describe, expect, it } from "vitest";
import { parseLocation } from "./parse-location.js";

const ok = (lat: number, lng: number) => ({ ok: true, location: { lat, lng } });

describe("parseLocation", () => {
  it.each([
    ["55.3959, 10.3883", ok(55.3959, 10.3883)],
    ["55.3959,10.3883", ok(55.3959, 10.3883)],
    ["  55.3959 10.3883  ", ok(55.3959, 10.3883)],
    ["-33.8688; 151.2093", ok(-33.8688, 151.2093)],
    ["55.39591234, 10.38831234", ok(55.395912, 10.388312)],
  ])("reads coordinates %s", (input, expected) => {
    expect(parseLocation(input)).toEqual(expected);
  });

  it("prefers the place pin over the viewport in a place link", () => {
    const link =
      "https://www.google.com/maps/place/Odense+Congress+Center/@55.3842,10.3712,17z/data=!3m1!4b1!4m6!3m5!1s0x0:0x0!8m2!3d55.384521!4d10.373458!16s";
    expect(parseLocation(link)).toEqual(ok(55.384521, 10.373458));
  });

  it("reads the viewport when there is no place pin", () => {
    expect(parseLocation("https://www.google.com/maps/@55.3959,10.3883,15z")).toEqual(ok(55.3959, 10.3883));
  });

  it.each([
    "https://www.google.com/maps?q=55.3959,10.3883",
    "https://maps.google.com/?ll=55.3959,10.3883&z=14",
    "https://www.google.com/maps/search/?api=1&query=55.3959%2C10.3883",
    "https://www.google.com/maps/dir/?api=1&destination=55.3959,10.3883",
    "www.google.com/maps?q=55.3959,10.3883",
  ])("reads query coordinates from %s", (link) => {
    expect(parseLocation(link)).toEqual(ok(55.3959, 10.3883));
  });

  it("explains that short links can't be read", () => {
    expect(parseLocation("https://maps.app.goo.gl/abc123")).toEqual({ ok: false, reason: "short-link" });
  });

  it.each([
    ["", "empty"],
    ["   ", "empty"],
    ["Odense", "unrecognised"],
    ["https://www.google.com/maps/place/Odense", "unrecognised"],
    ["https://www.google.com/maps?q=Odense", "unrecognised"],
    ["95, 10", "out-of-range"],
    ["55, 190", "out-of-range"],
  ])("refuses %s", (input, reason) => {
    expect(parseLocation(input)).toEqual({ ok: false, reason });
  });
});
