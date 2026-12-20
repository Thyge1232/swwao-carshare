// JWT-guard til GraphQL: validerer Bearer-tokens mod Keycloak og lægger brugeren på req.user.
import { Request, Response, NextFunction } from "express";
import jwt from "jsonwebtoken";
import jwksClient from "jwks-rsa";

const JWKS_URI = process.env.KEYCLOAK_JWKS_URI || "http://keycloak:8080/realms/carshare/protocol/openid-connect/certs";

const client = jwksClient({
    jwksUri: JWKS_URI,
    cache: true,
    cacheMaxEntries: 5,
    cacheMaxAge: 600000,
});

// Slår Keycloaks offentlige signeringsnøgle op ud fra tokenets "kid".
function getKey(header: jwt.JwtHeader, callback: jwt.SigningKeyCallback) {
    client.getSigningKey(header.kid, (err, key) => {
        if (err) {
            callback(err);
        } else {
            callback(null, key?.getPublicKey());
        }
    });
}

// Afviser kald uden gyldigt RS256-token; sætter ellers det afkodede token på req.user.
export function authMiddleware(req: Request, res: Response, next: NextFunction) {
    const authHeader = req.headers.authorization;

    if (!authHeader || !authHeader.startsWith("Bearer ")) {
        return res.status(401).json({ error: "Missing or invalid Authorization header" });
    }

    const token = authHeader.split(" ")[1];

    jwt.verify(token, getKey, { algorithms: ["RS256"] }, (err, decoded) => {
        if (err) {
            console.error("[Auth Error] Token validering fejlede:", err.message);
            return res.status(401).json({ error: "Invalid or expired token", details: err.message });
        }

        console.log(`[Auth Success] Bruger: ${(decoded as any).preferred_username || (decoded as any).sub}`);
        (req as any).user = decoded;
        next();
    });
}